using Canis.json;
using Canis.json.events;
using Canis.messages.timer;
using Canis.messageRouters;
using Canis.utils.ids;
using tuber.canis;

namespace RootEngineProbe;

// Root owns the turn bank, grace period, cancellation, and timeout-to-AI rule.
// Keep only the latest display messages so reconnecting clients see its clock.
internal sealed class NativeTurnTimers
{
    private sealed record Display(string Timer, string Json, long EndsAt, SavedTurnTimer Saved);
    private readonly Dictionary<string, Dictionary<string, Display>> recipients = new();
    private NativeTimerScheduler? scheduler;
    private readonly Dictionary<(string Timer, string Account), SavedTurnTimer> restored = new();
    private SavedTurnTimer? groupClock;

    public void Attach(TuberMatch match) => scheduler = new NativeTimerScheduler(match);
    public void Tick(HostedMatch host)
    {
        scheduler?.Tick();
        if (groupClock is not { } group) return;
        // Native ClearSimultaneousTimer sends HideTimer only after the last
        // response. Clear each finished player's clock for live guests too.
        var active = false;
        for (var index = 0; index < host.PlayerCount; index++)
        {
            var player = host.PlayerAt(index);
            var account = player.AccountID.ToString();
            if (!recipients.TryGetValue(account, out var own) || !own.TryGetValue(account, out var display) ||
                display.Timer != group.TimerID) continue;
            if (!player.IsAI && !host.Match.HasResigned(player.AccountID) &&
                host.Thread.HasPendingResponse(host.Thread.GetCounterForPlayerEntity(player)))
            {
                active = true;
                continue;
            }
            var hide = new HideTimer { AccountID = player.AccountID, TimerID = new TimerID(group.TimerID) };
            foreach (var seat in host.SeatInitialization)
                host.Match.DispatchMessage(seat.accountID, hide, false);
        }
        if (!active) groupClock = null;
    }
    public void Stop() { scheduler?.Dispose(); scheduler = null; }

    public void HideExpiredClock(TuberMatch match, AccountID account)
    {
        // The native timeout has already dropped this recipient by the time
        // it sends HideTimer to the other players. End only their own clock.
        var key = account.ToString();
        if (recipients.TryGetValue(key, out var clocks) && clocks.TryGetValue(key, out var display))
            match.DispatchMessage(account, new HideTimer { AccountID = account, TimerID = new TimerID(display.Timer) }, false);
    }

    public static void Configure(TuberMatch match)
    {
        var value = match.TuberMatchInitData.ValueForOption("Timers", "0");
        if (!int.TryParse(value, out var seconds) || seconds < 0)
            throw new InvalidDataException("The turn timer is invalid. Choose a timer in game setup and create the room again.");
        // Configure defaults these flags to true, even when Timers is zero.
        match.UseTimers = seconds > 0;
        if (seconds == 0) match.UseTurnTimers = false;
    }

    public static void RegisterGroupTimers(TuberMatch match)
    {
        if (!match.UseTimers) return;
        // Root installs only the single-player message names on this local
        // host. Unregistered group timers fall through as selection replies.
        var router = match.MessageRouter;
        var timers = router.subrouters[TimerMessageRouter.SET_TIMER_MSG_NAME];
        foreach (var name in new[] { TimerMessageRouter.SET_SIMULTANEOUS_TIMER_MSG_NAME, TimerMessageRouter.CLEAR_SIMULTANEOUS_TIMER_MSG_NAME })
            if (!router.subrouters.ContainsKey(name)) router.InstallSubrouter(name, timers);
    }

    public string Observe(AccountID recipient, DWDEvent message, TuberMatch match)
    {
        var nativeDisplay = message.TryCast<DisplayTimer>();
        var hide = message.TryCast<HideTimer>();
        if (nativeDisplay is null && hide is null) return JSON.ToJSON(message, false);
        var account = recipient.ToString();
        if (!recipients.TryGetValue(account, out var timers))
        {
            timers = new();
            recipients.Add(account, timers);
        }
        if (nativeDisplay is not null)
        {
            // Root's timestamp helper encodes local wall-clock ticks. Convert a
            // copy because the same native message is broadcast to every seat.
            var display = PublicClock(nativeDisplay);
            var timerID = display.TimerID.ToString();
            var timedAccount = display.AccountID.ToString();
            var simultaneous = match.TimerType == "SetSimultaneousTimer";
            // The native group uses one wait, but samples DateTime.Now
            // separately for each seat. Publish one deadline to all of them.
            if (restored.TryGetValue((timerID, timedAccount), out var original))
            {
                display.StartedAt = original.StartedAt;
                display.EndsAt = original.EndsAt;
                display.TotalTime = original.TotalTime;
                display.WaitTime = original.WaitTime;
            }
            else if (simultaneous && groupClock is { } clock && clock.TimerID == timerID)
            {
                display.StartedAt = clock.StartedAt;
                display.EndsAt = clock.EndsAt;
            }
            var saved = new SavedTurnTimer(timedAccount, timerID, "", display.WaitTime, display.TotalTime, display.StartedAt, display.EndsAt);
            if (simultaneous) groupClock = saved;
            var json = JSON.ToJSON(display, false);
            timers[timedAccount] = new(timerID, json, display.EndsAt, saved);
            return json;
        }
        if (hide is not null)
        {
            var id = hide.TimerID.ToString();
            var hiddenAccount = hide.AccountID?.ToString();
            foreach (var key in timers.Where(timer => timer.Value.Timer == id && (hiddenAccount is null || timer.Key == hiddenAccount))
                .Select(timer => timer.Key).ToArray()) timers.Remove(key);
        }
        return JSON.ToJSON(message, false);
    }

    public static DisplayTimer PublicClock(DisplayTimer native)
    {
        var display = JSON.Deserialize<DisplayTimer>(JSON.ToJSON(native, false));
        var local = Il2CppSystem.DateTime.Now;
        var correction = (local.ToUniversalTime().Ticks - local.Ticks) / TimeSpan.TicksPerMillisecond;
        display.StartedAt += correction;
        display.EndsAt += correction;
        return display;
    }

    public SavedTurnTimer[] Capture(HostedMatch host)
    {
        if (host.Match.TimerID is not { } active) return Array.Empty<SavedTurnTimer>();
        var id = active.ToString();
        var pending = host.SeatPlayers.Where(player => !player.IsAI && !host.Match.HasResigned(player.AccountID) &&
            host.Thread.HasPendingResponse(host.Thread.GetCounterForPlayerEntity(player))).Select(player => player.AccountID.ToString()).ToHashSet();
        return recipients.Values.SelectMany(timers => timers.Values).Where(timer => timer.Timer == id && pending.Contains(timer.Saved.Account))
            .Select(timer => timer.Saved with { Type = host.Match.TimerType }).DistinctBy(timer => timer.Account).ToArray();
    }

    public void Restore(HostedMatch host, SavedTurnTimer[] saved)
    {
        if (saved.Length == 0) return;
        if (!host.Match.UseTimers)
            throw new InvalidDataException("Saved countdowns conflict with disabled match timers. The checkpoint was not changed.");
        if (scheduler is null) throw new InvalidOperationException("Native timer scheduler is not attached.");
        if (saved.Any(timer => timer is null || string.IsNullOrWhiteSpace(timer.Account) || string.IsNullOrWhiteSpace(timer.TimerID) ||
            timer.StartedAt < 0 || timer.EndsAt > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ||
            timer.StartedAt > timer.EndsAt || timer.WaitTime < 0 || timer.TotalTime < 0))
            throw new InvalidDataException("Saved timer configuration is invalid. The checkpoint was not changed.");
        if (saved.Length > host.PlayerCount || saved.Select(timer => timer.Account).Distinct().Count() != saved.Length)
            throw new InvalidDataException("Saved timers do not match the private roster. The checkpoint was not changed.");
        var groups = saved.GroupBy(timer => timer.TimerID).ToArray();
        if (groups.Length != 1) throw new InvalidDataException("Saved timers contain more than one native selection group.");
        var group = groups[0].ToArray();
        var first = group[0];
        if (first.Type is not ("SetTimer" or "SetSimultaneousTimer") || first.Type == "SetTimer" && group.Length != 1 ||
            group.Any(timer => timer.Type != first.Type || timer.StartedAt != first.StartedAt ||
                timer.EndsAt != first.EndsAt || timer.WaitTime != first.WaitTime))
            throw new InvalidDataException("Saved timer configuration is invalid. The checkpoint was not changed.");
        var selections = new Il2CppSystem.Collections.Generic.Dictionary<AccountID, Networking.selection.messages.SelectionMessage>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var grace = Math.Max(0, first.EndsAt - first.StartedAt - first.WaitTime * 1000L);
        var wait = (int)Math.Min(int.MaxValue, Math.Max(0, Math.Ceiling((first.EndsAt - now - grace) / 1000d)));
        foreach (var timer in group)
        {
            var player = host.SeatPlayers.SingleOrDefault(candidate => candidate.AccountID.ToString() == timer.Account);
            if (player is null || player.IsAI || host.Match.HasResigned(player.AccountID))
                throw new InvalidDataException("A saved timer belongs to an unavailable human seat.");
            var counter = host.Thread.GetCounterForPlayerEntity(player);
            if (!host.Thread.HasPendingResponse(counter)) throw new InvalidDataException("A saved timer has no pending native decision.");
            selections.Add(player.AccountID, host.Thread.GetPlayerPendingResponse(counter).Item2.Selection);
        }
        foreach (var timer in group) restored[(timer.TimerID, timer.Account)] = timer;
        var id = new TimerID(first.TimerID);
        scheduler.SetRestoredDeadline(first.TimerID, first.StartedAt, first.EndsAt);
        host.Match.TimerID = id;
        host.Match.TimerType = first.Type;
        if (first.Type == "SetTimer")
        {
            var account = new AccountID(first.Account);
            host.Match.Write(new SetTimer { TimerID = id, AccountID = account, Wait = wait,
                SelectionMessage = selections[account] }, account);
        }
        else
        {
            host.Match.ActiveSimultaneousAccounts = selections;
            host.Match.Write(new SetSimultaneousTimer(host.Match.GameID) { TimerID = id, Wait = wait, SelectionMessageMap = selections }, new AccountID(first.Account));
        }
    }

    public string[] Snapshot(AccountID recipient)
    {
        if (!recipients.TryGetValue(recipient.ToString(), out var timers)) return Array.Empty<string>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return timers.Values.Where(timer => timer.EndsAt > now).Select(timer => timer.Json).ToArray();
    }
}
