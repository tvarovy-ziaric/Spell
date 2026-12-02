using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Spell.Client.Preflight;

internal static class SupportQueueChecks
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Support trace: " + message);
    }

    public static void Run(string allowlist)
    {
        string[] allowed = File.ReadAllLines(allowlist);
        foreach (var e in new[] { "app_start", "app_background", "app_resume" }) Check(allowed.Contains(e), e + " absent");
        var now = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        string secret = new string('a',64);
        string device = SupportQueue.DeviceCodeFor(secret);
        string expected = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret))).ToLowerInvariant()[..12];
        Check(device == expected && SupportQueue.DeviceCodeFor(new string('b', 64)) != device, "installation ID");
        bool badKey = false;
        try { SupportQueue.DeviceCodeFor(new string('A', 64)); } catch (ArgumentException) { badKey = true; }
        Check(badKey, "invalid secret accepted");
        Check(SupportQueue.SafeModel("  Pixel# (9)\n") == "Pixel (9)" && SupportQueue.SafeModel("🔥") == "unknown" &&
            SupportQueue.SafeModel(new string('r', 72)).Length == 64, "model sanitation");
        var directory = Directory.CreateTempSubdirectory("spell-support-");
        try
        {
            string path = directory.FullName;
            SupportQueue Open(int build = 7, int sdk = 35) => new(path, device, build, sdk, "A-phone", allowed, now);
            var queue = Open();
            Check(queue.Record("app_start", 0, now), "offline startup rejected");
            Check(!queue.Record("phone owner", 1, now) && !queue.Record("123456789012345", 1, now) &&
                !queue.Record(new string('a', 64), 1, now), "unlisted data entered queue");
            queue.SetSeat("invalid", "other");
            queue.Record("qr_scan", 2, now);
            var room = new string('c', 32);
            queue.SetSeat(room, "guest");
            queue.Record("seat_received", 3, now);
            queue.SetSeat("", "");
            queue.Record("app_background", 4, now);
            var page = queue.Next(now);
            Check(page.version == 1 && page.sdk == 35 && page.run.Length == 32 && page.events.Length == 4 && page.events[0].seq == 0 &&
                page.events[0].room == "" && page.events[1].role == "" && page.events[2].room == room &&
                page.events[2].role == "guest" && page.events[3].role == "", "seat correlation");
            var jsonOptions = new JsonSerializerOptions { IncludeFields = true };
            string before = JsonSerializer.Serialize(page, jsonOptions);
            using (var json = JsonDocument.Parse(before))
            {
                Check(json.RootElement.EnumerateObject().Select(p => p.Name).Order().SequenceEqual(
                    new[] { "build","events","model","run","sdk","version" }), "unexpected envelope fields");
                Check(json.RootElement.GetProperty("events")[0].EnumerateObject().Select(p => p.Name).Order().SequenceEqual(
                    new[] { "code","ms","role","room","seq" }), "unexpected event fields");
            }
            Check(!before.Contains(secret) && !Encoding.ASCII.GetString(File.ReadAllBytes(Path.Combine(path,"events.bin"))).Contains(secret),
                "credential included in spool or body");
            var replay = Open(8,36);
            replay.Record("app_start", 0, now);
            Check(JsonSerializer.Serialize(replay.Next(now), jsonOptions) == before, "restart changed batch or original build");
            var delivery = new SupportDelivery();
            Check(delivery.Complete(replay, page, 0, 0) == 2 && delivery.Complete(replay, page, 503, 0) == 4 &&
                delivery.Complete(replay, page, 429, 400) == 300 && replay.Next(now).run == page.run, "retry/backoff");
            Check(delivery.Complete(replay, page, 409, 0) == 0 && delivery.Limit == 1, "conflict isolation");
            var one = replay.Next(now, delivery.Limit);
            Check(one.events.Length == 1 && one.events[0].seq == 0, "single replay");
            delivery.Complete(replay, one, 409, 0);
            Check(replay.Next(now, 1).events[0].seq == 1, "conflict discarded other rows");
            delivery.Complete(replay, replay.Next(now), 204, 0);
            var secondRun = replay.Next(now);
            Check(delivery.Limit == 12 && secondRun.run != page.run && secondRun.events[0].seq == 0 &&
                secondRun.build == 8 && secondRun.sdk == 36, "run grouping after app update");
            replay.Acknowledge(page);
            Check(replay.Next(now).run == secondRun.run, "stale acknowledgement removed new run");
            replay.Acknowledge(secondRun);
            Check(replay.Next(now) == null, "acknowledged queue not empty");

            for (int i = 0; i < 215; i++) replay.Record("camera_begin", i+1, now);
            var full = replay.Next(now,1000);
            Check(full.events.Length == 12 && full.events[0].seq == 24, "oldest not evicted or batch limit exceeded");
            long bytes = directory.GetFiles().Sum(f => f.Length);
            Check(bytes * 2 < 100 * 1024, "queue and atomic replacement exceed 100 KiB");
            Check(replay.Next(now.AddHours(48)) == null && directory.GetFiles().Length == 0, "expired data persisted");

            replay.Record("camera_begin", 300, now);
            using (var file = File.Open(Path.Combine(path,"events.bin"), FileMode.Append))
                file.Write(new byte[] { 70, 0, 12 });
            var recovered = Open();
            Check(recovered.Next(now).events.Single().code == "camera_begin", "torn write hid complete row");
            recovered.Record("app_start", 0, now);
            recovered.Acknowledge(recovered.Next(now));
            Check(recovered.Next(now).events.Single().code == "app_start", "writing after corrupt tail");
            var other = new SupportQueue(path, SupportQueue.DeviceCodeFor(new string('b', 64)), 7, 0, "B", allowed, now);
            Check(other.Next(now) == null, "different installation inherited trace");
            Console.WriteLine("PASS support trace allowlist, privacy fields, installation/seat/run identity, replay, retry, conflict isolation, cap, retention and crash recovery");
        }
        finally { directory.Delete(true); }
    }
}
