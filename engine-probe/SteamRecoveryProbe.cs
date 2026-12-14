using System.Diagnostics;
using System.Text.Json;

namespace RootEngineProbe;

// Private test authority, real Steam self-connections. Each round loses
// acknowledgements on two seats while the other three must keep working.
internal sealed class SteamRecoveryProbe : IDisposable
{
    private readonly SteamHost host;
    private readonly List<RecoveringConnection> guests = new();
    private readonly List<Task<JsonElement>> replies = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly string[] tokens;
    private readonly int rounds;
    private readonly string directory = Path.Combine(BepInEx.Paths.GameRootPath, "..", "results", "steam-probe");
    private SteamGuest? firstTransport;
    public bool ProtectedPendingMove { get; private set; }
    private int step;
    public int Snapshots { get; private set; }

    public SteamRecoveryProbe(SteamNative api, JsonElement config, int rounds)
    {
        this.rounds = rounds;
        tokens = config.GetProperty("tokens").Deserialize<string[]>() ?? throw new InvalidDataException("Missing test seats.");
        host = new(api, config.GetProperty("port").GetInt32(), tokens);
        try
        {
            for (var seat = 2; seat <= 6; seat++)
            {
                var invitation = host.Invitation(seat);
                guests.Add(new(() =>
                {
                    var transport = new SteamGuest(api, invitation);
                    if (invitation.Seat == 2) firstTransport ??= transport;
                    return transport;
                }, () => clock.Elapsed.TotalSeconds, invitation.Token));
                replies.Add(guests[^1].Exchange(new { op = "join", token = invitation.Token }));
            }
        }
        catch { Dispose(); throw; }
    }

    public bool Tick()
    {
        host.Tick();
        if (step == 1 && !ProtectedPendingMove && File.Exists(Path.Combine(directory, "move-pending")))
        {
            // The loopback authority has the move and is delaying its reply.
            // Drop the guest before the host receives that reply.
            firstTransport?.Dispose();
            if (!host.Connected(2))
            {
                if (host.ReleaseSeat(2)) throw new InvalidOperationException("Reassignment raced an unfinished move.");
                ProtectedPendingMove = true;
                File.WriteAllText(Path.Combine(directory, "seat-protected"), "ok");
            }
        }
        foreach (var guest in guests) guest.Tick();
        if (replies.Any(reply => !reply.IsCompleted)) return false;
        for (var i = 0; i < guests.Count; i++)
        {
            var reply = replies[i].GetAwaiter().GetResult();
            var lost = step > 0 && (step + i) % 5 < 2;
            if (!reply.GetProperty("ok").GetBoolean() || reply.GetProperty("seat").GetInt32() != i + 1 ||
                reply.GetProperty("accepted").GetInt32() != step || reply.GetProperty("reset").GetBoolean() != (step == 0 || lost))
                throw new InvalidDataException($"Seat {i + 2} missed its expected board at recovery step {step}.");
            if (lost) Snapshots++;
        }
        if (step == rounds) return true;
        step++;
        replies.Clear();
        for (var i = 0; i < guests.Count; i++)
            replies.Add(guests[i].Exchange(new { op = "targets", token = tokens[i + 1], counter = step }));
        return false;
    }

    public void Dispose()
    {
        foreach (var guest in guests) guest.Dispose();
        host.Dispose();
    }
}
