using Canis.attributes;
using Canis.data;
using Canis.json;
using Canis.messages.timer;
using Canis.utils.ids;
using HarmonyLib;
using Networking.selection.messages;
using Networking.selection.messages.outgoing;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RootEngineProbe;

// Diagnostic only. Root's opening normally asks just one player. Give two
// more seats independent copies of that pending selection to exercise the
// native group timer. This disposable match tests timing, not faction rules.
internal static class NativeSimultaneousTimerProbe
{
    private static readonly int[] Seats = { 0, 2, 5 };
    private static readonly List<int> Responses = new();
    private static HostedMatch? observed;
    private static int authorityThread;

    private static void Response(Canis.Match __instance, Il2CppSystem.Object __0, AccountID __1)
    {
        if (observed is not { } host || host.Match.Pointer != __instance.Pointer ||
            __0.TryCast<ISelectionCounter>() is not { } reply) return;
        var counter = reply.GetCounter();
        Responses.Add(Environment.CurrentManagedThreadId == authorityThread && host.Thread.HasPendingResponse(counter) &&
            host.Thread.GetPlayerEntityForCounter(counter).AccountID.ToString() == __1.ToString() ? counter : -1);
    }

    public static HostedMatch Start(string checkpoint, out int[] expiredCounters)
    {
        var init = HostedMatch.CreateInitialization(true);
        init.AddOption("Timers", "30");
        var host = new HostedMatch(init);
        try
        {
            var first = host.PlayerAt(0);
            var counter = host.Thread.GetCounterForPlayerEntity(first);
            var pending = host.Thread.GetPlayerPendingResponse(counter).Item2;
            host.Match.Write(new ClearTimer { TimerID = host.Match.TimerID }, first.AccountID);
            var selections = new Il2CppSystem.Collections.Generic.Dictionary<AccountID, SelectionMessage>();
            selections.Add(first.AccountID, pending.Selection);
            foreach (var seat in Seats.Skip(1))
            {
                var player = host.PlayerAt(seat);
                var copy = JSON.Deserialize<PendingSelection>(JSON.ToJSON(pending, false));
                copy.Selection.Counter = host.Match.GetNextSelectionCounter();
                var choices = new Il2CppSystem.Collections.Generic.List<PendingSelection>();
                choices.Add(copy);
                player.SetAttribute(TCAttributes.PendingSelections, choices);
                selections.Add(player.AccountID, copy.Selection);
            }
            var id = new TimerID(Guid.NewGuid().ToString());
            host.Match.ActiveSimultaneousAccounts = selections;
            host.Match.TimerID = id;
            host.Match.TimerType = "SetSimultaneousTimer";
            host.Match.Write(new SetSimultaneousTimer(host.Match.GameID)
                { TimerID = id, Wait = 30, SelectionMessageMap = selections }, first.AccountID);
            var before = Capture(host, Seats, "created");
            if (before.Select(timer => timer.EndsAt).Distinct().Count() != 1)
                throw new InvalidOperationException("One simultaneous timer published different deadlines.");
            RejectMismatchedTimers(host, before);
            MatchCheckpoint.Save(host, checkpoint);
            host.Timers.Stop();
            host = MatchCheckpoint.Load(checkpoint);
            if (!before.SequenceEqual(Capture(host, Seats, "restored")))
                throw new InvalidOperationException("Simultaneous timers changed after recovery.");

            // Seat three answered. No other deadline should be cleared.
            var answered = host.PlayerAt(2);
            host.Match.Write(new ClearSimultaneousTimer { TimerID = host.Match.TimerID, AccountID = answered.AccountID }, answered.AccountID);
            answered.SetAttribute(TCAttributes.PendingSelections, new Il2CppSystem.Collections.Generic.List<PendingSelection>());
            host.Timers.Tick(host);
            var remaining = Capture(host, new[] { 0, 5 }, "cleared");
            MatchCheckpoint.Save(host, checkpoint);
            host.Timers.Stop();
            var document = JsonNode.Parse(File.ReadAllText(checkpoint))?.AsObject()
                ?? throw new InvalidDataException("Missing simultaneous probe save.");
            var end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1500;
            document["Timers"] = JsonSerializer.SerializeToNode(remaining.Select(timer => timer with
                { WaitTime = 1, TotalTime = 1, StartedAt = end - 6000, EndsAt = end }));
            File.WriteAllText(checkpoint, document.ToJsonString());
            host = MatchCheckpoint.Load(checkpoint);
            Capture(host, new[] { 0, 5 }, "resumed");
            expiredCounters = new[] { 0, 5 }.Select(seat => host.Thread.GetCounterForPlayerEntity(host.PlayerAt(seat))).ToArray();
            authorityThread = Environment.CurrentManagedThreadId;
            observed = host;
            new Harmony("local.root.timer-probe").Patch(AccessTools.Method(typeof(Canis.Match), "Write"),
                prefix: new HarmonyMethod(typeof(NativeSimultaneousTimerProbe), nameof(Response)));
            return host;
        }
        catch
        {
            host.Timers.Stop();
            throw;
        }
        finally { File.Delete(checkpoint); }
    }

    private static void RejectMismatchedTimers(HostedMatch host, SavedTurnTimer[] saved)
    {
        var other = saved[1];
        foreach (var changed in new[]
        {
            other with { Type = "SetTimer" }, other with { TimerID = Guid.NewGuid().ToString() },
            other with { WaitTime = other.WaitTime + 1 }, other with { EndsAt = other.EndsAt + 1 },
            other with { StartedAt = other.StartedAt - 1 }
        })
        {
            try { host.Timers.Restore(host, new[] { saved[0], changed, saved[2] }); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("The host accepted inconsistent clocks in one simultaneous selection.");
        }
        if (!saved.SequenceEqual(Capture(host, Seats, "after malformed groups")))
            throw new InvalidOperationException("A malformed timer changed the running group.");
    }

    private static SavedTurnTimer[] Capture(HostedMatch host, int[] seats, string stage)
    {
        var saved = host.Timers.Capture(host).OrderBy(timer => timer.Account).ToArray();
        var expected = seats.Select(seat => host.PlayerAt(seat).AccountID.ToString()).OrderBy(id => id);
        if (!saved.Select(timer => timer.Account).SequenceEqual(expected) ||
            saved.Any(timer => timer.Type != "SetSimultaneousTimer"))
        {
            var pending = host.SeatPlayers.Count(player => host.Thread.HasPendingResponse(host.Thread.GetCounterForPlayerEntity(player)));
            var clocks = host.SeatPlayers.Select(player => host.Timers.Snapshot(player.AccountID).Length);
            throw new InvalidOperationException($"{stage} expected {seats.Length} simultaneous decisions, captured {saved.Length}, pending {pending}, active {host.Match.ActiveSimultaneousAccounts.Count}, type {host.Match.TimerType}, clocks {string.Join(",", clocks)}.");
        }
        for (var i = 0; i < host.PlayerCount; i++)
        {
            var count = host.Timers.Snapshot(host.PlayerAt(i).AccountID).Length;
            if (count != seats.Length)
                throw new InvalidOperationException($"{stage} seat {i + 1} saw {count} simultaneous countdowns instead of {seats.Length}.");
        }
        return saved;
    }

    public static object Finish(HostedMatch host, int[] expiredCounters)
    {
        // Unlike a single timer, the group handler has Root make an AI
        // choice on the first timeout instead of permanently resigning.
        observed = null;
        var unresolved = expiredCounters.Count(host.Thread.HasPendingResponse);
        if (!Responses.OrderBy(id => id).SequenceEqual(expiredCounters.OrderBy(id => id)) || unresolved != 0 || host.Match.GameOverD)
            throw new InvalidOperationException($"Expected {expiredCounters.Length} timeout responses, saw {Responses.Count} ({Responses.Count(id => id == -1)} misrouted), unresolved {unresolved}, ended {host.Match.GameOverD}.");
        return new { status = "constructed-group-restored", pending = Seats.Length, cleared = 1, expired = expiredCounters.Length };
    }
}
