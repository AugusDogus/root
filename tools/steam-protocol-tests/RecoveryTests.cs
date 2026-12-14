using System.Text.Json;
using RootEngineProbe;

internal static class RecoveryTests
{
    private sealed class Connection : IMatchConnection
    {
        public bool Fail;
        public bool Interrupted;
        public TaskCompletionSource<JsonElement>? Delayed;
        public readonly List<string> Operations = new();
        public JsonElement LastRequest;
        public Task<JsonElement> Exchange(object request)
        {
            LastRequest = JsonSerializer.SerializeToElement(request);
            Operations.Add(LastRequest.GetProperty("op").GetString() ?? "");
            return Fail ? Task.FromException<JsonElement>(new IOException("Lost acknowledgement"))
                : Delayed?.Task ?? Task.FromResult(JsonSerializer.SerializeToElement(new { ok = true, reset = true }));
        }
        public void Tick()
        {
            if (Interrupted) throw new IOException("Idle connection closed");
        }
        public void Dispose() { }
    }
    public static void Run()
    {
        IdleDisconnect();
        RejoinFromLastBoard();
        InterruptedMove();
        var broken = new Connection { Fail = true };
        var recovered = new Connection();
        var created = 0;
        double now = 0;
        using var connection = new RecoveringConnection(() => ++created == 1 ? broken : recovered, () => now, "test-seat");
        var move = connection.Exchange(new { op = "targets" });
        connection.Tick();
        if (move.IsCompleted || !connection.Reconnecting) throw new Exception("A lost move was reported complete");
        now = 10;
        connection.Tick();
        if (!move.GetAwaiter().GetResult().GetProperty("reset").GetBoolean()) throw new Exception("Recovery missed the current snapshot");
        if (!broken.Operations.SequenceEqual(new[] { "targets" }) || !recovered.Operations.SequenceEqual(new[] { "join" }))
            throw new Exception("Recovery replayed an uncertain move");
        if (connection.Reconnecting) throw new Exception("Recovery status never cleared");

        var retries = 0;
        using var unreachable = new RecoveringConnection(() => { retries++; return new Connection { Fail = true }; }, () => now, "test-seat");
        var uncertain = unreachable.Exchange(new { op = "targets" });
        var exhausted = false;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            now += 20;
            try { unreachable.Tick(); }
            catch (IOException) { exhausted = true; break; }
        }
        if (!exhausted || retries != 7 || !uncertain.IsFaulted)
            throw new Exception("An unreachable host did not exhaust its bounded recovery attempts");
        try { uncertain.GetAwaiter().GetResult(); }
        catch (IOException error) when (error.Message.Contains("Reconnect")) { return; }
        throw new Exception("Exhausted recovery did not explain how to reconnect");
    }

    private static void RejoinFromLastBoard()
    {
        var first = new Connection { Delayed = new() };
        var second = new Connection();
        var now = 0d;
        var attempt = 0;
        using var recovery = new RecoveringConnection(() => attempt++ == 0 ? first : second, () => now, "seat");
        var board = recovery.Exchange(new { op = "poll", after = 10 });
        first.Delayed.SetResult(JsonSerializer.SerializeToElement(new { ok = true, messages = new[] { "move" }, next = 11 }));
        recovery.Tick();
        if (!board.IsCompletedSuccessfully) throw new Exception("Missing board before disconnect.");
        first.Fail = true;
        var move = recovery.Exchange(new { op = "targets" });
        recovery.Tick();
        now = 5;
        recovery.Tick();
        if (!move.IsCompletedSuccessfully || !second.Operations.SequenceEqual(new[] { "join" }) ||
            !second.LastRequest.TryGetProperty("resumeAfter", out var cursor) || cursor.GetInt32() != 11)
            throw new Exception("Rejoining a loaded board must request the updates after its last received cursor.");
    }

    private static void IdleDisconnect()
    {
        var dropped = new Connection { Interrupted = true };
        var reply = new TaskCompletionSource<JsonElement>();
        var replacement = new Connection { Delayed = reply };
        double now = 0;
        var attempts = 0;
        using var connection = new RecoveringConnection(() => attempts++ == 0 ? dropped : replacement, () => now, "seat");
        connection.Tick();
        now = 5;
        connection.Tick();
        var poll = connection.Exchange(new { op = "poll" });
        connection.Tick();
        if (!replacement.Operations.SequenceEqual(new[] { "join" }) || poll.IsCompleted)
            throw new Exception("Polling during a delayed reconnect must wait for the new snapshot without another exchange");
        reply.SetResult(JsonSerializer.SerializeToElement(new { ok = true, reset = true }));
        connection.Tick();
        if (!poll.IsCompletedSuccessfully || !poll.Result.GetProperty("reset").GetBoolean() || connection.Reconnecting)
            throw new Exception("An idle disconnect lost the recovered board");
    }

    private static void InterruptedMove()
    {
        // Vary which ticks fail and when an old in-flight acknowledgement
        // arrives. Only joins may be issued after the first move.
        var random = new Random(7931);
        for (var trial = 0; trial < 500; trial++)
        {
            var stale = new TaskCompletionSource<JsonElement>();
            var transports = new List<Connection> { new() { Interrupted = true, Delayed = stale } };
            for (int i = random.Next(6); i > 0; i--) transports.Add(new() { Fail = true });
            transports.Add(new());
            double now = 0;
            var index = 0;
            using var recovery = new RecoveringConnection(() => transports[index++], () => now, "seat");
            var choice = recovery.Exchange(new { op = "targets" });
            while (!choice.IsCompleted && now < 100)
            {
                recovery.Tick();
                if (random.Next(3) == 0) stale.TrySetResult(JsonSerializer.SerializeToElement(new { ok = true }));
                now += random.Next(1, 4);
            }
            if (!choice.IsCompletedSuccessfully || !choice.Result.GetProperty("reset").GetBoolean() ||
                !transports[0].Operations.SequenceEqual(new[] { "targets" }) ||
                transports.Skip(1).Any(transport => !transport.Operations.SequenceEqual(new[] { "join" })))
                throw new Exception($"Lost or replayed a move in recovery trial {trial}");
        }
    }
}
