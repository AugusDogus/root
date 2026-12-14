using System.Diagnostics;
using System.Text.Json;
using UnityEngine;

namespace RootEngineProbe;

// Root owns its multiplayer session and the lifetime of its separate rules process.
public sealed class SteamSessionBehaviour : MonoBehaviour
{
    private readonly bool playerLaunch = Environment.GetEnvironmentVariable("ROOT_FRIENDS_LAUNCHER") == "1";
    private readonly Stopwatch clock = new();
    private readonly string lab = Path.GetFullPath(Path.Combine(BepInEx.Paths.GameRootPath, ".."));
    private SteamNative? api;
    private SteamHost? host;
    private RecoveringConnection? guest;
    private SteamInvitations? invitations;
    private HostTable? table;
    private PrivateClient? client;
    private SteamInvitation? accepted;
    private string message = "Waiting for Steam to sign in…";
    private string? error;
    private bool showFriends;
    private int inviteSeat = 2;
    private MatchSetup hostedSetup = new();
    private SteamFriend[] friends = Array.Empty<SteamFriend>();
    private Vector2 scroll;
    private NativeMenu? menu;
    private Task<AuthorityEndpoint>? startingHost;
    private PrivateSession? session;
    private dwd.core.commands.Command? leavingMatch;
    private bool cleaned;
    private bool reconnecting;
    private Task? returningHome;
    public SteamSessionBehaviour(IntPtr pointer) : base(pointer) { }
    public void Start()
    {
        clock.Start();
        UnityEngine.Object.DontDestroyOnLoad(gameObject);
        session = new PrivateSession(lab);
        File.Delete(Path.Combine(lab, "session-command.txt"));
        Status("menu");
        if (Environment.GetEnvironmentVariable("ROOT_LAB_MODE") is "steam-menu" or "steam-menu-test" or "steam-online-test")
        {
            menu = new NativeMenu(lab, (save, setup, initialization) =>
            {
                if (host is not null || guest is not null || accepted is not null || startingHost is not null)
                    throw new InvalidOperationException("A match is already starting. Close Root before starting another.");
                startingHost = session.StartHost(save, setup, initialization);
                Status("starting");
            }, () => invitations);
        }
        Application.targetFrameRate = playerLaunch ? 60 : 20;
        if (!playerLaunch) QualitySettings.SetQualityLevel(0, true);
    }
    public void Update()
    {
        NativeFrameProfile.Active?.Frame();
        using var profile = NativeFrameProfile.Active?.Measure("session");
        if (!playerLaunch) AudioListener.volume = 0;
        try
        {
            if (!playerLaunch)
            {
                var command = Path.Combine(lab, "session-command.txt");
                if (File.Exists(command) && File.ReadAllText(command) == "quit") { File.Delete(command); Application.Quit(); return; }
            }
            if (returningHome is { } returning)
            {
                if (!returning.IsCompleted) return;
                returningHome = null;
                returning.GetAwaiter().GetResult();
                if (UnityEngine.Object.FindObjectOfType<tuber.client.match.behaviours.TuberEntitiesProvider>() != null)
                {
                    leavingMatch = new tuber.client.match.commands.TuberExitMatch(false);
                    dwd.core.commands.CommandExecutor.Get().Execute(leavingMatch);
                }
                else
                {
                    // Landing is a prompt, not an addressable scene key.
                    // Let its native display command load the menu backdrop.
                    menu?.ShowLanding();
                    Status("menu");
                }
            }
            if (leavingMatch is { } leaving)
            {
                if (!leaving.Completed) return;
                leavingMatch = null;
                menu?.Reset();
                Status("menu");
            }
            using (NativeFrameProfile.Active?.Measure("menu"))
                menu?.Update((float)clock.Elapsed.TotalSeconds);
            if (error is not null) return;
            if (api is null)
            {
                // Steam and Root signal readiness independently on cold starts.
                // A warm launch can accept an invitation as soon as both are ready.
                if (!Steamworks.SteamClient.IsValid || !Steamworks.SteamClient.IsLoggedOn ||
                    tuber.client.utils.TuberPrefs.SeenFirstTimeStrategicViewTutorialPrompt is null)
                {
                    if (clock.Elapsed.TotalSeconds > 120) throw new IOException("Steam or Root did not finish initializing. Check Steam, then stop and restart this session.");
                    return;
                }
                Initialize();
            }
            if (startingHost is { IsCompleted: true } && api is { } hostApi)
            {
                var readyHost = startingHost;
                startingHost = null;
                InitializeHost(hostApi, readyHost.GetAwaiter().GetResult());
                Status("hosting");
            }
            if (accepted is { } invitation && guest is null && host is null && api is { } ready)
            {
                guest = new(() => new SteamGuest(ready, invitation), () => clock.Elapsed.TotalSeconds, invitation.Token);
                client = new(invitation.Token, guest.Exchange);
                AttachControls();
                message = $"Connecting to Steam host as seat {invitation.Seat}…";
                menu?.Connecting("Joining your friends…", "Opening your seat at the table.");
            }
            if (session?.HostExited == true) throw new IOException("The private host exited. Return to the menu to resume your saved match.");
            using (NativeFrameProfile.Active?.Measure("steam"))
            {
                host?.Tick();
                guest?.Tick();
            }
            if (guest?.Reconnecting == true)
            {
                client?.DiscardQueuedMoves();
                if (!reconnecting) menu?.Connecting("Reconnecting…", "Checking the current board. Your last move will not be repeated.", ReturnHome);
                reconnecting = true;
            }
            using (NativeFrameProfile.Active?.Measure("client"))
                client?.Update((float)clock.Elapsed.TotalSeconds);
            if (client?.ReopeningBoard == true)
            {
                if (!reconnecting) menu?.Connecting("Reopening your board…", "Loading the current pieces and turn.", ReturnHome);
                reconnecting = true;
                return;
            }
            if (reconnecting && guest?.Reconnecting != true && client?.ConnectionInterrupted == false)
            {
                reconnecting = false;
                // LobbyChanged rebuilds its own controls when the reply arrives.
                if (menu?.IsPlaying == true) menu.ReturnToBoard();
            }
            if (client is not null && host is not null)
            {
                hostedSetup = client.Setup;
                menu?.SetHostedSetup(hostedSetup);
            }
            if (menu is { IsPlaying: false } && client?.ReceivedMessages > 0 &&
                UnityEngine.Object.FindObjectOfType<tuber.client.match.behaviours.TuberEntitiesProvider>()?.TuberEntities?.allPlayers.Count == 6)
                menu.Playing(host is not null);
        }
        catch (Exception failure)
        {
            client?.DiscardQueuedMoves();
            error = failure.Message;
            Status("error");
            menu?.Error(error, accepted is not null ? Reconnect : null, ReturnHome);
            File.WriteAllText(Path.Combine(lab, "steam-status.json"), JsonSerializer.Serialize(new { error }));
            // Keep the host and its saved match alive while a player reads the error.
            guest?.Dispose();
        }
    }
    private void Initialize()
    {
        api = new();
        invitations = new(api, invitation =>
        {
            // Acceptance arrives from Steam's explicit Join action. Never replace a running match.
            if (guest is null && host is null && accepted is null && startingHost is null) accepted = invitation;
        }, detail => menu?.Notice("Invitation needs an update", detail));
        var mode = Environment.GetEnvironmentVariable("ROOT_LAB_MODE");
        if (mode == "steam-host")
        {
            InitializeHost(api);
        }
        else if (mode == "steam-client")
        {
            using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(lab, "steam-config.json")));
            var text = config.RootElement.GetProperty("invite").GetString() ?? "";
            if (!SteamInvitation.TryParse(text, out accepted)) throw new InvalidDataException("Invalid Steam invitation. Ask the host for a new seat invitation.");
        }
        else message = "Ready for a Steam invitation. Ask your host to invite you, then click Join in Steam.";
    }
    private void InitializeHost(SteamNative ready, AuthorityEndpoint? configuration = null)
    {
        // Retained only for standalone development probes that start their own host.
        configuration ??= JsonSerializer.Deserialize<AuthorityEndpoint>(File.ReadAllText(Path.Combine(lab, "steam-config.json")))
            ?? throw new InvalidDataException("Missing host configuration.");
        var port = configuration.Port;
        var tokens = configuration.Tokens;
        hostedSetup = configuration.Setup.ValueKind == JsonValueKind.Object
            ? MatchSetup.Parse(configuration.Setup.GetRawText(), pendingLobby: configuration.Pending) : new();
        menu?.SetHostedSetup(hostedSetup);
        host = new(ready, port, tokens, Enumerable.Range(2, 5).Where(seat => hostedSetup.IsHumanSeat(seat - 1)).ToArray(),
            identity => invitations?.NameFor(identity) ?? "Steam friend");
        client = new(port, tokens[0]) { DisplayName = MatchLobby.CleanName(invitations?.NameFor(host.Identity) ?? "Host") };
        AttachControls();
        if (!playerLaunch)
        {
            var texts = new[] { "" }.Concat(Enumerable.Range(2, 5).Select(seat => hostedSetup.IsHumanSeat(seat - 1) ? host.Invitation(seat).Encode() : "")).ToArray();
            File.WriteAllText(Path.Combine(lab, "steam-status.json"), JsonSerializer.Serialize(new { invitations = texts }));
        }
        message = "Steam host ready. Invite friends using the button below.";
    }
    private void Reconnect()
    {
        if (api is not { } ready || accepted is not { } invitation) return;
        guest?.Dispose();
        guest = new(() => new SteamGuest(ready, invitation), () => clock.Elapsed.TotalSeconds, invitation.Token);
        if (client is null) { client = new(invitation.Token, guest.Exchange); AttachControls(); }
        else client.ReplaceTransport(guest.Exchange);
        error = null;
        File.Delete(Path.Combine(lab, "steam-status.json"));
        menu?.Connecting("Reconnecting…", "Checking your seat and the current board.", ReturnHome);
        reconnecting = true;
    }
    private void AttachControls()
    {
        if (client is not { } active) return;
        table = host is not null && invitations is not null ? new HostTable(active, host, invitations) : null;
        menu?.AttachMatch(active, table, ReturnHome);
    }
    public void OnGUI()
    {
        if (menu is not null) return;
        if (error is not null) { GUI.Box(new Rect(20, 20, 760, 100), error); return; }
        if (host is null)
        {
            if (client?.ReceivedMessages is not > 0) GUI.Box(new Rect(20, 20, 760, 65), message);
            return;
        }
        if (GUI.Button(new Rect(20, 90, 170, 32), "Invite Steam friends"))
        {
            showFriends = !showFriends;
            if (showFriends && table is not null) friends = table.Friends();
        }
        if (!showFriends) return;
        GUI.Box(new Rect(20, 125, 640, 460), "Steam invitations (friends must open the mod launcher first)");
        for (var seat = 2; seat <= 6; seat++)
            if (GUI.Button(new Rect(35 + (seat - 2) * 120, 155, 112, 30), $"{seat}. {MatchSetup.FactionName(hostedSetup.Factions[seat - 1])}")) inviteSeat = seat;
        GUI.Label(new Rect(35, 190, 600, 45), $"Selected seat: {inviteSeat}. {message}");
        scroll = GUI.BeginScrollView(new Rect(35, 240, 605, 330), scroll, new Rect(0, 0, 580, friends.Length * 36));
        for (var index = 0; index < friends.Length; index++)
        {
            var friend = friends[index];
            if (GUI.Button(new Rect(0, index * 36, 560, 32), $"Invite {friend.Label} to seat {inviteSeat}"))
            {
                if (table is not null) message = HostTable.Message(table.Invite(inviteSeat, friend.Id));
            }
        }
        GUI.EndScrollView();
    }
    private void ReturnHome()
    {
        if (returningHome is not null || leavingMatch is not null) return;
        client?.Stop(); client = null;
        guest?.Dispose(); guest = null;
        host?.Dispose(); host = null; table = null;
        friends = Array.Empty<SteamFriend>(); showFriends = false;
        File.Delete(Path.Combine(lab, "steam-status.json"));
        accepted = null; error = null; reconnecting = false;
        returningHome = session?.Stop() ?? Task.CompletedTask;
        if (startingHost is { } abandoned)
            _ = abandoned.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        startingHost = null;
        menu?.Connecting("Returning to the menu…", "Your hosted match remains saved.");
        Status("returning");
    }
    private void Status(string phase)
    {
        if (playerLaunch) return;
        var path = Path.Combine(lab, "session-status.json");
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new { phase, error = error ?? "", save = session?.Save, processId = Environment.ProcessId }));
        File.Move(temporary, path, true);
    }
    private void Cleanup()
    {
        if (cleaned) return;
        cleaned = true;
        client?.Stop(); client = null;
        guest?.Dispose(); guest = null;
        host?.Dispose(); host = null;
        invitations?.Dispose(); invitations = null;
        api?.Dispose(); api = null;
        try { session?.Stop().GetAwaiter().GetResult(); Status("stopped"); }
        catch (Exception failure) { BepInEx.Logging.Logger.CreateLogSource("Private Session").LogError($"Host cleanup failed: {failure}"); }
    }
    public void OnApplicationQuit() => Cleanup();
    public void OnDestroy() { Cleanup(); menu?.Destroy(); }
}
