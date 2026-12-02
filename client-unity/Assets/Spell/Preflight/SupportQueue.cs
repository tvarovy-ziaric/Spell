using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

#nullable disable
namespace Spell.Client.Preflight
{
    public sealed class SupportDelivery
    {
        int backoff = 2;
        public int Limit { get; private set; } = 12;

        public int Complete(SupportQueue queue, SupportBatch batch, long status, int retryAfterSeconds)
        {
            if (status == 204)
            {
                queue.Acknowledge(batch);
                backoff = 2;
                Limit = 12;
                return 0;
            }
            // A whole batch can fail validation because of one row. Isolate that row first.
            if (status == 400 || status == 409 || status == 422)
            {
                if (batch.events.Length == 1) queue.Acknowledge(batch);
                Limit = 1;
                return 0;
            }
            int wait = status == 429 ? Math.Max(backoff, Math.Min(300, retryAfterSeconds)) : backoff;
            backoff = Math.Min(60, backoff * 2);
            return wait;
        }
    }

    [Serializable]
    public sealed class SupportEvent
    {
        public int seq, ms;
        public string code, room, role;
    }

    [Serializable]
    public sealed class SupportBatch
    {
        public int version = 1, build, sdk;
        public string model, run;
        public SupportEvent[] events;
    }

    // One writer on the Unity main thread. Events are appended before the action they diagnose.
    // The short binary prefix on each row lets a new process recover the previous complete rows.
    public sealed class SupportQueue
    {
        const int Magic = 0x31505453, MaxRows = 192, MaxRowBytes = 256, MaxFileBytes = 46 * 1024;
        readonly string file, deviceCode, run = Guid.NewGuid().ToString("N"), model;
        readonly HashSet<string> allowed;
        readonly int build, sdk;
        readonly List<Row> rows = new List<Row>();
        int nextSequence, lastMs;
        bool rewrite;
        string room = "", role = "";

        sealed class Row
        {
            public long utcTicks;
            public int build, sdk;
            public string model, run;
            public SupportEvent item;
        }

        public SupportQueue(string directory, string deviceCode, int build, int sdk, string model, IEnumerable<string> allowedCodes, DateTime now)
        {
            if (!IsHex(deviceCode, 12) || build < 1 || sdk < 0 || sdk > 100) throw new ArgumentException("Invalid installation metadata.");
            Directory.CreateDirectory(directory);
            file = Path.Combine(directory, "events.bin");
            this.deviceCode = deviceCode;
            this.build = build;
            this.sdk = sdk;
            this.model = SafeModel(model);
            allowed = new HashSet<string>(allowedCodes, StringComparer.Ordinal);
            if (File.Exists(file + ".tmp"))
            {
                if (File.Exists(file)) File.Delete(file + ".tmp");
                else File.Move(file + ".tmp", file);
            }
            if (File.Exists(file)) Load();
            if (Prune(now) || rewrite) Compact();
        }

        public static string DeviceCodeFor(string secret)
        {
            if (!IsHex(secret, 64)) throw new ArgumentException("Invalid support key.");
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.ASCII.GetBytes(secret));
            return BitConverter.ToString(bytes, 0, 6).Replace("-", "").ToLowerInvariant();
        }

        static bool IsHex(string text, int length) => text != null && text.Length == length &&
            text.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

        public static string SafeModel(string value)
        {
            var label = new StringBuilder(64);
            foreach (char c in value ?? "")
            {
                if (label.Length == 64) break;
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ||
                    c == ' ' || c == '_' || c == '.' || c == '-' || c == '(' || c == ')') label.Append(c);
            }
            string model = label.ToString().Trim();
            return model.Length == 0 ? "unknown" : model;
        }

        static bool ValidGuid(string value) => IsHex(value, 32) &&
            Guid.TryParseExact(value, "N", out var guid) && guid != Guid.Empty;

        static bool ValidSeat(string room, string role) =>
            (role == "" && room == "") || ((role == "founder" || role == "guest") && (room == "" || ValidGuid(room)));

        public void SetSeat(string room, string role)
        {
            this.room = this.role = "";
            if (ValidSeat(room, role)) { this.room = room; this.role = role; }
        }

        public bool Record(string code, long elapsedMs, DateTime now)
        {
            if (code == null || code.Length > 64 || !allowed.Contains(code) || nextSequence == int.MaxValue) return false;
            lastMs = (int)Math.Min(int.MaxValue, Math.Max(lastMs, elapsedMs));
            var row = new Row { utcTicks = now.Ticks, build = build, sdk = sdk, model = model, run = run,
                item = new SupportEvent { seq = nextSequence++, ms = lastMs,
                    code = code, room = room, role = role } };
            rewrite |= Prune(now);
            while (rows.Count >= MaxRows) { rows.RemoveAt(0); rewrite = true; }
            rows.Add(row);
            try
            {
                if (rewrite || !File.Exists(file) || new FileInfo(file).Length + MaxRowBytes + 2 > MaxFileBytes) Compact();
                else
                {
                    using var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.None);
                    using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
                    WriteRow(writer, row);
                    writer.Flush();
                    stream.Flush(true);
                }
            }
            catch (IOException) { rewrite = true; throw; }
            catch (UnauthorizedAccessException) { rewrite = true; throw; }
            return true;
        }

        public SupportBatch Next(DateTime now, int limit = 12)
        {
            if (Prune(now) || rewrite) Compact();
            if (rows.Count == 0) return null;
            var first = rows[0];
            return new SupportBatch { build = first.build, sdk = first.sdk, model = first.model, run = first.run,
                events = rows.TakeWhile(r => r.run == first.run).Take(Math.Max(1, Math.Min(12, limit)))
                    .Select(r => r.item).ToArray() };
        }

        public void Acknowledge(SupportBatch batch)
        {
            if (batch == null || batch.events.Length == 0) return;
            var accepted = new HashSet<int>(batch.events.Select(e => e.seq));
            if (rows.RemoveAll(r => r.run == batch.run && accepted.Contains(r.item.seq)) > 0) Compact();
        }

        bool Prune(DateTime now)
        {
            long oldest = now.AddHours(-48).Ticks;
            long latest = now.AddHours(48).Ticks;
            return rows.RemoveAll(r => r.utcTicks <= oldest || r.utcTicks > latest) != 0;
        }

        static void WriteRow(BinaryWriter target, Row row)
        {
            using var data = new MemoryStream(MaxRowBytes);
            using var w = new BinaryWriter(data, Encoding.UTF8, true);
            w.Write(row.utcTicks); w.Write(row.build); w.Write(row.sdk); w.Write(row.model); w.Write(row.run);
            w.Write(row.item.seq); w.Write(row.item.ms); w.Write(row.item.code); w.Write(row.item.room); w.Write(row.item.role);
            w.Flush();
            if (data.Length > MaxRowBytes) throw new InvalidDataException("Support row exceeds limit.");
            target.Write((ushort)data.Length);
            target.Write(data.GetBuffer(), 0, (int)data.Length);
        }

        void Compact()
        {
            rewrite = true;
            if (rows.Count == 0) { File.Delete(file); File.Delete(file + ".tmp"); rewrite = false; return; }
            using (var stream = new FileStream(file + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(deviceCode);
                foreach (var row in rows) WriteRow(writer, row);
                writer.Flush();
                if (stream.Length > MaxFileBytes) throw new InvalidDataException("Support queue exceeds limit.");
                stream.Flush(true);
            }
            if (File.Exists(file)) File.Replace(file + ".tmp", file, null);
            else File.Move(file + ".tmp", file);
            rewrite = false;
        }

        void Load()
        {
            using var stream = File.OpenRead(file);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            rewrite = true;
            if (stream.Length > MaxFileBytes || stream.Length < 17 || reader.ReadInt32() != Magic) return;
            // Do not send restored rows using another installation's identity.
            if (reader.ReadByte() != 12 || Encoding.ASCII.GetString(reader.ReadBytes(12)) != deviceCode) return;
            while (stream.Length - stream.Position >= 2 && rows.Count < MaxRows)
            {
                int size = reader.ReadUInt16();
                if (size == 0 || size > MaxRowBytes || size > stream.Length - stream.Position) return;
                using var record = new BinaryReader(new MemoryStream(reader.ReadBytes(size)), Encoding.UTF8);
                try
                {
                    var r = new Row { utcTicks = record.ReadInt64(), build = record.ReadInt32(), sdk = record.ReadInt32(), model = record.ReadString(),
                        run = record.ReadString(), item = new SupportEvent { seq = record.ReadInt32(), ms = record.ReadInt32(),
                            code = record.ReadString(), room = record.ReadString(), role = record.ReadString() } };
                    if (record.BaseStream.Position != size || r.utcTicks < 1 || r.utcTicks > DateTime.MaxValue.Ticks ||
                        r.build < 1 || r.sdk < 0 || r.sdk > 100 || r.model != SafeModel(r.model) || !ValidGuid(r.run) || r.item.seq < 0 ||
                        r.item.ms < 0 || !allowed.Contains(r.item.code) || !ValidSeat(r.item.room, r.item.role)) continue;
                    rows.Add(r);
                }
                catch (Exception e) when (e is IOException || e is FormatException) { /* Damaged row has a known end. */ }
            }
        }
    }
}
