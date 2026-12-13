using Canis.actions;
using Canis.messages;
using Canis.messages.sequence;
using Canis.utils.ids;
using HarmonyLib;
using Networking.selection.messages;

namespace RootEngineProbe;

// Root builds a separate, obfuscated MessageAction for each player, then
// skips delivery to AI controllers. A former player still owns their view.
internal static class NativeSpectators
{
    private static WeakReference<HostedMatch>? current;
    private static readonly HashSet<string> watching = new();

    public static void Watch(HostedMatch host, AccountID account)
    {
        if (current is null)
        {
            new Harmony("local.root.private-spectators").Patch(AccessTools.Method(typeof(MessageAction), "execute"),
                prefix: new HarmonyMethod(typeof(NativeSpectators), nameof(Deliver)));
        }
        if (current is null || !current.TryGetTarget(out var previous) || previous != host)
        {
            current = new(host);
            watching.Clear();
        }
        watching.Add(account.ToString());
    }

    private static void Deliver(MessageAction __instance)
    {
        if (current is null || !current.TryGetTarget(out var host) || __instance.Match?.Pointer != host.Match.Pointer ||
            __instance.player is not { IsAI: true } player || !watching.Contains(player.AccountID.ToString())) return;
        var message = __instance.message;
        if (message is null || message.TryCast<SelectionMessage>() is not null) return;
        if (message.TryCast<GameMessage>() is { } game)
        {
            game.GameID = host.Match.GameID;
            message = new SequenceMessage(null, game.Cast<IGameMessage>());
        }
        host.Match.DispatchMessage(player.AccountID, message, false);
    }
}
