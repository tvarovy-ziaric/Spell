using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;

namespace Spell.Server;

internal static class SupportDiagnostics
{
    internal const string Maintenance = """
        CREATE TABLE IF NOT EXISTS spell_support_events (
          device_hash text NOT NULL, run uuid NOT NULL, seq integer NOT NULL,
          ms integer NOT NULL, code text NOT NULL, room text NOT NULL, role text NOT NULL,
          build integer NOT NULL, model text NOT NULL, received_at timestamptz NOT NULL DEFAULT now(),
          PRIMARY KEY (device_hash, run, seq));
        ALTER TABLE spell_support_events ADD COLUMN IF NOT EXISTS sdk integer NOT NULL DEFAULT 0;
        CREATE INDEX IF NOT EXISTS spell_support_time ON spell_support_events(received_at);
        CREATE INDEX IF NOT EXISTS spell_support_device ON spell_support_events(left(device_hash,12),received_at DESC);
        CREATE INDEX IF NOT EXISTS spell_support_room ON spell_support_events(room,received_at DESC) WHERE room <> '';
        DELETE FROM spell_support_events WHERE received_at < now() - interval '7 days';
        """;

    sealed record Event(int Seq, int Ms, string Code, string Room, string Role);
    sealed record Batch(int Version, int Build, string Model, string Run, Event[] Events, int Sdk = 0);
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        AllowDuplicateProperties = false, MaxDepth = 5
    };
    static HashSet<string> Codes()
    {
        using var stream = typeof(SupportDiagnostics).Assembly.GetManifestResourceStream("Spell.SupportEventsV1")
            ?? throw new InvalidOperationException("Missing support event contract.");
        using var reader = new StreamReader(stream);
        return new(reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.Ordinal);
    }

    // Fixed-size counters irrespective of the number of submitted identities or network addresses.
    sealed class IntakeLimit
    {
        readonly int[] byNetwork = new int[64];
        readonly Stopwatch clock = Stopwatch.StartNew();
        long window;
        int total;

        public bool Accept(HttpContext ctx)
        {
            var ip = ctx.Connection.RemoteIpAddress;
            if (ip != null && IPAddress.IsLoopback(ip) && IPAddress.TryParse(ctx.Request.Headers["CF-Connecting-IP"], out var client))
                ip = client;
            int slot = (ip?.GetHashCode() ?? 0) & 63;
            lock (byNetwork)
            {
                long now = clock.ElapsedMilliseconds / 60_000;
                if (now != window) { window = now; total = 0; Array.Clear(byNetwork); }
                if (byNetwork[slot] >= 24 || total >= 64) return false;
                byNetwork[slot]++;
                total++;
                return true;
            }
        }
    }

    static bool LowerHex(string value, int size) =>
        value?.Length == size && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    static bool Valid(Batch? batch, HashSet<string> codes)
    {
        if (batch is not { Version: 1, Build: > 0, Sdk: >= 0 and <= 100, Model.Length: >= 1 and <= 64, Events.Length: >= 1 and <= 12 } ||
            !LowerHex(batch.Run,32) || !Guid.TryParseExact(batch.Run,"N",out var run) || run == Guid.Empty ||
            string.IsNullOrWhiteSpace(batch.Model) ||
            !batch.Model.All(c => char.IsAsciiLetterOrDigit(c) || " _-.()".Contains(c))) return false;
        int lastSeq = -1, lastMs = -1;
        foreach (var e in batch.Events)
        {
            if (e == null || e.Seq <= lastSeq || e.Ms < 0 || e.Ms < lastMs ||
                !codes.Contains(e.Code) || e.Role is not ("" or "founder" or "guest") ||
                e.Room != "" && (!LowerHex(e.Room,32) || !Guid.TryParseExact(e.Room,"N",out var room) || room == Guid.Empty)) return false;
            lastSeq = e.Seq; lastMs = e.Ms;
        }
        return true;
    }

    public static void MapSupportDiagnostics(this WebApplication app, NpgsqlDataSource? db)
    {
        var codes = Codes();
        var limit = new IntakeLimit();
        app.MapPost("/v1/diagnostics/support", async (HttpContext ctx, CancellationToken stop) =>
        {
            if (db == null) return Results.StatusCode(503);
            if (!limit.Accept(ctx))
            {
                ctx.Response.Headers.RetryAfter = "60";
                return Results.StatusCode(429);
            }
            string secret = ctx.Request.Headers["X-Spell-Device"].ToString();
            if (!LowerHex(secret,64)) return Results.Unauthorized();
            if (!ctx.Request.HasJsonContentType()) return Results.StatusCode(415);
            Batch? batch;
            try { batch = await ctx.Request.ReadFromJsonAsync<Batch>(Options, stop); }
            catch (JsonException) { return Results.BadRequest(); }
            if (!Valid(batch, codes)) return Results.BadRequest();
            string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(secret)));
            try { return await Store(db, digest, batch!, stop) ? Results.NoContent() : Results.Conflict(); }
            catch (NpgsqlException) { return Results.StatusCode(503); }
        });
    }

    const string Unnest = "unnest($5::integer[],$6::integer[],$7::text[],$8::text[],$9::text[]) AS e(seq,ms,code,room,role)";
    static async Task<bool> Store(NpgsqlDataSource db, string digest, Batch batch, CancellationToken stop)
    {
        await using var connection = await db.OpenConnectionAsync(stop);
        await using var tx = await connection.BeginTransactionAsync(stop);
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue(digest);
        cmd.Parameters.AddWithValue(Guid.ParseExact(batch.Run,"N"));
        cmd.Parameters.AddWithValue(batch.Build);
        cmd.Parameters.AddWithValue(batch.Model);
        cmd.Parameters.AddWithValue(batch.Events.Select(e=>e.Seq).ToArray());
        cmd.Parameters.AddWithValue(batch.Events.Select(e=>e.Ms).ToArray());
        cmd.Parameters.AddWithValue(batch.Events.Select(e=>e.Code).ToArray());
        cmd.Parameters.AddWithValue(batch.Events.Select(e=>e.Room).ToArray());
        cmd.Parameters.AddWithValue(batch.Events.Select(e=>e.Role).ToArray());
        cmd.Parameters.AddWithValue(batch.Sdk);
        cmd.CommandText = $"""
            INSERT INTO spell_support_events(device_hash,run,build,model,seq,ms,code,room,role,sdk)
              SELECT $1,$2,$3,$4,e.seq,e.ms,e.code,e.room,e.role,$10 FROM {Unnest}
              ORDER BY e.seq ON CONFLICT DO NOTHING
            """;
        await cmd.ExecuteNonQueryAsync(stop);
        cmd.CommandText = $"""
            SELECT count(*) FROM {Unnest} JOIN spell_support_events s ON
              (s.device_hash,s.run,s.build,s.model,s.seq,s.ms,s.code,s.room,s.role,s.sdk) =
              ($1,$2,$3,$4,e.seq,e.ms,e.code,e.room,e.role,$10)
            """;
        if ((long)(await cmd.ExecuteScalarAsync(stop))! != batch.Events.Length) return false;
        await tx.CommitAsync(stop);
        return true;
    }
}
