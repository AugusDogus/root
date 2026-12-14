using System.Text.Json;
using BepInEx.Logging;
using Canis.json;
using Canis.json.events;
using Canis.utils.ids;
using HarmonyLib;
using Networking.selection.messages.outgoing;
using Networking.selection.targetresponse;
using tuber.canis;
using tuber.canis.data.matchinitdata;
using tuber.client.match.canis;
using tuber_canis.data;

namespace RootEngineProbe;

// All Unity and IL2CPP calls stay on the main thread. Only TCP/JSON runs in tasks.
internal sealed class PrivateClient
{
    private static readonly ManualLogSource Log = BepInEx.Logging.Logger.CreateLogSource("Private Client");
    public static PrivateClient? Active { get; private set; }
    private readonly int port;
    private readonly string token;
    private Func<object, Task<JsonElement>> exchange;
    private readonly Queue<object> outgoing = new();
    private string? queuedChat;
    private readonly Queue<string> incoming = new();
    private sealed record ReceivedResponse(JsonElement Body, long SentAt, long ReceivedAt);
    private Task<ReceivedResponse>? pending;
    private TuberCanisMatch? relay;
    private tuber.client.match.commands.TuberExitMatch? reopening;
    private float reopenDeadline;
    private int cursor;
    private float nextPoll;
    private bool launched;
    private AccountID? account;
    private dwd.core.account.SerializableAccount? localAccount;
    private static dwd.core.account.SerializableAccount? accountForSnapshot;
    private static bool patched;
    public int ReceivedMessages { get; private set; }
    public int Cursor => cursor;
    public int BoardReopens { get; private set; }
    public bool ReopeningBoard => reopening is not null || BoardReopens > 0 && relay is null;
    public int AcceptedChoices { get; private set; }
    public SelectionOffer? Offer { get; private set; }
    public string? Notice { get; set; }
    public bool GameOver { get; private set; }
    public bool Transitioning { get; private set; }
    public bool ConnectionInterrupted { get; private set; }
    public Action? ConfirmResignation { get; set; }
    public string? Winner { get; private set; }
    public MatchStanding[] Standings { get; private set; } = Array.Empty<MatchStanding>();
    public MatchSetup Setup { get; private set; } = new();
    public TablePlayer[] Players { get; private set; } = Array.Empty<TablePlayer>();
    public SeatStatus[] Lobby { get; private set; } = Array.Empty<SeatStatus>();
    public int Seat { get; private set; }
    public bool Watching => Seat > 0 && Seat <= Lobby.Length && Lobby[Seat - 1].State == "Resigned";
    public string DisplayName { get; set; } = "";
    public Dictionary<string, string>? JoinMetadata { get; set; }
    public JsonElement? PendingLobby { get; private set; }
    public Action<JsonElement>? LobbyChanged { get; set; }
    public Action? LobbyStarted { get; set; }
    public Action? LobbyRejected { get; set; }
    public Action<ChatEntry[]>? ChatChanged { get; set; }
    private long chatVersion = -1;
    private PublicTable? table;
    private readonly PrivateHostClock hostClock = new();
    public long ServerTimeMilliseconds => hostClock.Estimate(Environment.TickCount64);
    public void SendChat(string text)
    {
        if (ConnectionInterrupted)
            Notice = "Chat is disconnected. Your message was not sent. Try again after reconnecting.";
        else if (queuedChat is not null)
            Notice = "One message is already waiting. Send your next message after it appears in chat.";
        else if (!MatchChat.ValidText(text))
            Notice = "Your message was not sent. Use 1 to 500 characters on one line.";
        else queuedChat = text;
    }
    public void LobbyCommand(string op, Dictionary<string, string>? metadata) => outgoing.Enqueue(new { op, token, metadata });
    public void ReleaseLobbySeat(int seat) => outgoing.Enqueue(new { op = "lobby-release", token, target = seat - 1 });
    public void Ready(bool ready) => outgoing.Enqueue(new { op = "ready", token, ready });
    private void RefreshSeat() => outgoing.Enqueue(RecoveringConnection.Join(token, launched ? cursor : null));

    public void Resign()
    {
        if (Watching) return;
        if (ConnectionInterrupted)
        {
            Notice = "The host is disconnected, so your resignation could not be sent. Return to the menu or wait for the host to resume the match.";
            return;
        }
        Transitioning = true;
        outgoing.Enqueue(new { op = "resign", token });
        RefreshSeat();
    }
    public void DiscardQueuedMoves()
    {
        outgoing.Clear();
        if (queuedChat is not null)
        {
            queuedChat = null;
            Notice = "The connection dropped before your queued message could be sent. Check chat before sending it again.";
        }
        Transitioning = false;
        ConnectionInterrupted = true;
    }
    public void ReplaceTransport(Func<object, Task<JsonElement>> transport)
    {
        if (pending is { } abandoned) _ = abandoned.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        pending = null;
        DiscardQueuedMoves();
        chatVersion = -1;
        exchange = transport;
        RefreshSeat();
    }

    public void Stop()
    {
        if (Active == this) Active = null;
    }

    public PrivateClient(string file) : this(ReadConnection(file)) { }
    public PrivateClient(int port, string token) : this((port, token)) { }

    private static (int Port, string Token) ReadConnection(string file)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(file));
        var port = config.RootElement.GetProperty("port").GetInt32();
        var token = config.RootElement.GetProperty("token").GetString() ?? throw new InvalidDataException("Missing private seat token.");
        if (port < 1 || port > 65535 || token.Length != 32)
            throw new InvalidDataException("Invalid private host connection file.");
        return (port, token);
    }

    private PrivateClient((int Port, string Token) connection) : this(connection.Token, null)
    { port = connection.Port; }

    public PrivateClient(string token, Func<object, Task<JsonElement>>? transport)
    {
        this.token = token;
        exchange = transport ?? (request => Task.Run(() => Exchange(request)));
        Active = this;
        if (patched) return;
        patched = true;
        var harmony = new Harmony("local.root.privateclient");
        harmony.Patch(AccessTools.Method(typeof(boardgames.account.AccountExtensions), "ToSerializableAccount"),
            prefix: new HarmonyMethod(typeof(PrivateClient), nameof(ProvidePrivateAccount)));
        harmony.Patch(AccessTools.Method(typeof(TuberMatch), nameof(TuberMatch.Start), Type.EmptyTypes),
            prefix: new HarmonyMethod(typeof(PrivateClient), nameof(SkipLocalAuthority)));
        harmony.Patch(AccessTools.Method(typeof(TuberCanisMatch), nameof(TuberCanisMatch.Configure), new[] { typeof(TuberMatchInitData) }),
            postfix: new HarmonyMethod(typeof(PrivateClient), nameof(BindRelay)));
        foreach (var arguments in new[] { new[] { typeof(Il2CppSystem.Object) }, new[] { typeof(Il2CppSystem.Object), typeof(AccountID) } })
            harmony.Patch(AccessTools.Method(typeof(TuberCanisMatch), nameof(TuberCanisMatch.Write), arguments),
                prefix: new HarmonyMethod(typeof(PrivateClient), nameof(SendChoice)));
        harmony.Patch(AccessTools.Method(typeof(tuber.client.match.prompt.behaviours.SettingsPromptBehaviour), "Event_ResignGame"),
            prefix: new HarmonyMethod(typeof(PrivateClient), nameof(ResignFromSettings)));
        NativeVagabondLayout.Install(harmony);
        NativePlayerSheet.Install(harmony);
        NativeBoardPanels.Install(harmony);
    }

    private static bool ResignFromSettings(tuber.client.match.prompt.behaviours.SettingsPromptBehaviour __instance)
    {
        if (Active?.ConfirmResignation is not { } confirm) return true;
        // The stock result also exits the board before our host can acknowledge.
        __instance.Event_Back();
        confirm();
        return false;
    }

    public void Update(float now)
    {
        if (reopening is { } exit)
        {
            if (now > reopenDeadline)
                throw new IOException("Root could not reopen your board. Return to the menu and rejoin your seat. The game is still on the host.");
            if (!exit.Completed || NativeMenu.ReadyLanding() == null) return;
            reopening = null;
            launched = false;
            relay = null;
        }
        if (pending is { IsCompleted: true })
        {
            var received = pending.GetAwaiter().GetResult();
            var response = received.Body;
            // A long absence can outlive the bounded event history. Root
            // doesn't redraw a loaded board from a second initial snapshot.
            // Leave only the local playmat and consume this reply on a fresh
            // one. Keep the Steam connection, seat and host running.
            if (launched && relay != null && response.TryGetProperty("reset", out var full) && full.GetBoolean() &&
                response.GetProperty("next").GetInt32() != cursor)
            {
                DiscardQueuedMoves();
                BoardReopens++;
                reopenDeadline = now + 90;
                reopening = new(false);
                dwd.core.commands.CommandExecutor.Get().Execute(reopening);
                return;
            }
            ConnectionInterrupted = false;
            pending = null;
            if (response.TryGetProperty("serverTime", out var clock) && clock.TryGetInt64(out var milliseconds))
                hostClock.Observe(milliseconds, received.SentAt, received.ReceivedAt);
            if (response.GetProperty("ok").GetBoolean() == false)
            {
                var code = response.GetProperty("error").GetString();
                Log.LogWarning($"Private host rejected a request: {code}");
                if (code is "InvalidChat" or "ChatRateLimited")
                {
                    Notice = code == "ChatRateLimited" ? "Wait a second before sending another message. Your last message was not sent."
                        : "Your message was not sent. Use 1 to 500 characters on one line.";
                    return;
                }
                if (code == "LobbyAlreadyStarted")
                {
                    LobbyRejected?.Invoke();
                    outgoing.Clear();
                    RefreshSeat();
                    return;
                }
                if (PendingLobby is not null && code is "FactionUnavailable" or "PlayersMissing" or "HostOnly" or "LobbyNotStarted")
                {
                    LobbyRejected?.Invoke();
                    Notice = code switch
                    {
                        "FactionUnavailable" => "That faction is already taken or conflicts with the table. Choose another faction.",
                        "PlayersMissing" => "A human seat is still waiting or disconnected. Invite your friends and wait for them to join before starting.",
                        "HostOnly" => "Only the host can start this match.",
                        _ => "The game is still in the lobby. Wait for the host to start."
                    };
                    outgoing.Clear();
                    RefreshSeat();
                    return;
                }
                if (code is "Unauthorized" or "BotSeat") throw new InvalidDataException("This seat invitation is no longer valid. Ask the host for a new invitation.");
                if (code == "SnapshotTooLarge") throw new InvalidDataException("This board is too large to synchronize with this mod version. The host's save is preserved. Keep it for a newer release.");
                if (code is not ("NoSuchSelection" or "WrongPlayer" or "UnsupportedSelection" or "InvalidSource" or "InvalidTarget" or "EngineDidNotAdvance" or "InvalidSelection" or "InvalidCursor" or "MatchFinished" or "SeatResigned" or "ResignationFailed" or "MatchBusy"))
                    throw new IOException("The host could not complete the request. Check Steam and ask the host to check its game. Saved moves remain on the host.");
                outgoing.Clear();
                Transitioning = false;
                var detail = code switch
                {
                    "UnsupportedSelection" => "This kind of action is not supported by this release yet.",
                    "MatchBusy" => "Root is still finishing a change to the table.",
                    "SeatResigned" => "Root's AI now controls this resigned faction.",
                    "MatchFinished" => "This match has finished.",
                    "WrongPlayer" => "This decision belongs to another player.",
                    _ => "The host could not accept that choice. The turn or available choices may have changed."
                };
                Notice = detail + " The board will refresh so you can check the current turn. If this blocks play, keep the save and report the action.";
                RefreshSeat();
                return;
            }
            if (response.TryGetProperty("chat", out var chat) && chat.ValueKind != JsonValueKind.Null)
            {
                var update = MatchChat.Parse(chat);
                chatVersion = update.Version;
                ChatChanged?.Invoke(update.Messages);
            }
            if (response.TryGetProperty("phase", out var phase) && phase.GetString() == "lobby")
            {
                PendingLobby = response;
                Seat = response.GetProperty("seat").GetInt32() + 1;
                Setup = MatchSetup.Parse(response.GetProperty("setup"), pendingLobby: true);
                Lobby = response.TryGetProperty("lobby", out var presence) ? MatchLobby.Parse(presence) : Array.Empty<SeatStatus>();
                LobbyChanged?.Invoke(response);
            }
            else if (response.TryGetProperty("messages", out var messages))
            {
                if (PendingLobby is not null) { PendingLobby = null; LobbyStarted?.Invoke(); }
                var snapshot = response.TryGetProperty("reset", out var reset) && reset.GetBoolean();
                if (snapshot)
                { outgoing.Clear(); incoming.Clear(); }
                GameOver = response.GetProperty("gameOver").GetBoolean();
                Transitioning = response.TryGetProperty("transitioning", out var transition) && transition.GetBoolean();
                Winner = response.GetProperty("winner").GetString();
                table = PublicTable.Read(response, table, snapshot);
                (Setup, Players, Lobby) = (table.Setup, table.Players, table.Seats);
                if (Winner is { } winner)
                    Winner = Players.FirstOrDefault(player => player.Account == winner)?.FactionName;
                if (launched == false)
                    Launch(response);
                foreach (var message in messages.EnumerateArray())
                    incoming.Enqueue(message.GetRawText());
                cursor = response.GetProperty("next").GetInt32();
                Offer = response.GetProperty("offer").Deserialize<SelectionOffer>();
            }
            else if (!response.TryGetProperty("chatAccepted", out _))
                AcceptedChoices++;
        }
        if (relay is not null && account is not null)
            while (incoming.TryDequeue(out var json))
            {
                var message = JSON.Deserialize<DWDEvent>(json);
                if (message.TryCast<Canis.messages.timer.DisplayTimer>() is { } timer)
                    message = NativeTimerUI.ForClient(timer, ServerTimeMilliseconds);
                if (message.TryCast<Canis.messages.sequence.SequenceMessage>()?.Msg.TryCast<tuber.canis.messages.GameResults>() is { } results)
                {
                    // Root's victory scene has only four player slots and leaves
                    // the board. Keep the board and show our six-player standings.
                    Standings = MatchStanding.Ordered(results.results.Select(Standing));
                    ReceivedMessages++;
                    continue;
                }
                var state = message.TryCast<Canis.messages.sequence.SequenceMessage>()?.Msg.TryCast<Canis.messages.SerializedGameState>();
                if (state is not null)
                {
                    // This field identifies locally controlled players, not the roster.
                    // The native offline bootstrap otherwise treats all six as local.
                    state.PlayerAccounts = new[] { account };
                }
                // Single-seat initialization normally consults the official login.
                // Supply our local identity only within this snapshot dispatch.
                accountForSnapshot = state is null ? null : localAccount;
                try { relay.MessageDispatcher(account, message); }
                finally { accountForSnapshot = null; }
                ReceivedMessages++;
            }
        if (pending is null && now >= nextPoll)
        {
            object request;
            if (outgoing.TryDequeue(out var choice)) request = choice;
            else if (queuedChat is { } text)
            {
                queuedChat = null;
                request = new { op = "chat", token, text };
            }
            else if (launched) request = new { op = "poll", token, after = cursor, chatVersion, tableVersion = table?.Version };
            else request = new { op = PendingLobby is not null ? "poll" : "join", token, after = cursor, chatVersion,
                name = DisplayName, metadata = JoinMetadata };
            pending = ExchangeWithReceipt(request);
            nextPoll = now + 0.25f;
        }
    }

    private static MatchStanding Standing(tuber.canis.messages.GameResultsEntry entry)
    {
        MatchStanding.Finish result;
        if (entry.coalitionFaction != Factions.Invalid)
            result = new MatchStanding.Finish.Coalition((int)entry.coalitionFaction);
        else if (entry.wasDominanceWin || entry.dominanceSuit != Suits.Invalid)
            result = new MatchStanding.Finish.Dominance(entry.dominanceSuit == Suits.Invalid ? "" : entry.dominanceSuit.ToString());
        else if (entry.showScores)
            result = new MatchStanding.Finish.Points(entry.score);
        else result = new MatchStanding.Finish.Unscored();
        return new MatchStanding((int)entry.faction, entry.didWin, result);
    }

    private async Task<ReceivedResponse> ExchangeWithReceipt(object request)
    {
        var sentAt = Environment.TickCount64;
        var response = await exchange(request).ConfigureAwait(false);
        return new(response, sentAt, Environment.TickCount64);
    }

    private JsonElement Exchange(object request)
    {
        var reply = AuthorityWire.Exchange(port, JsonSerializer.SerializeToUtf8Bytes(request));
        using var response = JsonDocument.Parse(reply);
        return response.RootElement.Clone();
    }

    private void Launch(JsonElement response)
    {
        var init = new TuberMatchInitData(new GameID(response.GetProperty("gameId").GetString())) { DoNotShufflePlayers = true };
        init.AddOption("matchType", "Live");
        // The board scene and expansion controls are chosen before snapshots arrive.
        // Forward only public settings, never the host's initialization/checkpoint.
        var nativeConfiguration = response.TryGetProperty("initialization", out var native) && native.ValueKind == JsonValueKind.Object;
        if (nativeConfiguration) init = NativeClientConfiguration.Parse(native, response.GetProperty("roster"));
        else NativeMatchSetup.Apply(init, Setup);
        var seat = response.GetProperty("seat").GetInt32();
        Seat = seat + 1;
        var index = 0;
        foreach (var player in Players)
        {
            var id = new AccountID(player.Account);
            if (index == seat)
            {
                account = id;
                localAccount = new dwd.core.account.SerializableAccount
                {
                    AccountID = id, Username = player.Name,
                    Attributes = new Canis.attributes.SerializableAttributes()
                };
            }
            if (!nativeConfiguration)
                init.AddTuberPlayer(NativeMatchSetup.Player(player.Name, id, index, Setup));
            index++;
        }
        if (index != 6 || account is null) throw new InvalidDataException("Host did not return a six-seat roster with our seat.");
        dwd.core.account.AccountProvider.Find().InitializeWithOfflineID(account);
        dwd.core.commands.CommandExecutor.Get().Execute(new tuber.client.match.commands.PlayOfflineMatch(init, false));
        launched = true;
        Log.LogInfo($"Loading private match as seat {seat + 1}");
    }

    private static bool SkipLocalAuthority()
    {
        Log.LogInfo("Local authority disabled; the private host owns the match");
        return false;
    }

    private static bool ProvidePrivateAccount(ref dwd.core.account.SerializableAccount __result)
    {
        if (accountForSnapshot is not { } identity) return true;
        __result = identity;
        return false;
    }

    private static void BindRelay(TuberCanisMatch __instance)
    {
        if (Active is not { account: { } id } client) return;
        __instance.localAccountID = id;
        client.relay = __instance;
        Log.LogInfo("Native match relay connected to the private host");
    }

    internal static bool SendChoice(Il2CppSystem.Object __0)
    {
        if (Active is not { ConnectionInterrupted: false, Watching: false } client) return false;
        // Root requests chat history automatically when opening the board.
        // Chat is outside this protocol; this read is not a failed player move.
        if (__0.TryCast<Canis.game.messages.chat.GetGameChat>() is not null) return false;
        if (__0.TryCast<tuber.canis.messages.ChosenRiverfolkPrices>() is { } prices)
        {
            client.outgoing.Enqueue(new { op = "prices", client.token, counter = prices.counter,
                handCard = prices.Selection[RiverfolkService.HandCard], riverboats = prices.Selection[RiverfolkService.Riverboats],
                mercenaries = prices.Selection[RiverfolkService.Mercenaries] });
            return false;
        }
        var selection = __0.TryCast<SelectionWithTargets>();
        if (selection is not null && selection.selection is null)
        {
            client.outgoing.Enqueue(new { op = "pass", client.token, counter = selection.counter });
            Log.LogInfo($"Sending native pass {selection.counter} to the private host");
            return false;
        }
        if (selection?.selection is { } selectedTarget)
        {
            var choices = new List<TargetChoice>();
            foreach (var target in selectedTarget.targetResponses)
            {
                if (target.TryCast<EntityListTargetResponse>() is { } entities)
                    choices.Add(new TargetChoice.Entities(entities.EntityList.Select(id => id.ToString()).ToArray()));
                else if (target.TryCast<IntTargetResponse>() is { } number)
                    choices.Add(new TargetChoice.Number(number.Amount));
                else
                {
                    client.Unsupported(target.GetIl2CppType().FullName);
                    return false;
                }
            }
            client.outgoing.Enqueue(new { op = "targets", client.token, counter = selection.counter,
                source = selectedTarget.entityID.ToString(), targets = choices.Select(choice => choice.ToWire()).ToArray() });
            Log.LogInfo($"Sending native selection {selection.counter} to the private host");
        }
        else if (__0.TryCast<dwd.core.match.messages.outgoing.GameCustomChoice>() is { } custom)
        {
            // Root omits Selection when declining. Its generated nullable
            // getter also cannot wrap that null IL2CPP value, so use the native
            // serializer for this field while matching the actual message type.
            using var document = JsonDocument.Parse(JSON.ToJSON(custom, false));
            int? choice = document.RootElement.GetProperty("value").TryGetProperty("selection", out var selected)
                && selected.ValueKind != JsonValueKind.Null ? selected.GetInt32() : null;
            client.outgoing.Enqueue(new { op = "custom", client.token, counter = custom.Counter, choice });
            Log.LogInfo($"Sending native custom choice {custom.Counter} to the private host");
        }
        else if (__0.TryCast<zen.src.matchMaking.messages.ResignPBMGame>() is not null)
            client.Resign();
        else client.Unsupported(__0.GetIl2CppType().FullName);
        return false;
    }

    private void Unsupported(string kind)
    {
        Log.LogWarning($"Unsupported private action: {kind}");
        Notice = "This action is not supported by this release yet. No move was sent. The board will refresh. If this blocks your turn, keep the save and report which action you selected.";
        outgoing.Clear();
        RefreshSeat();
    }
}
