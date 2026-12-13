using TMPro;
using UnityEngine;
using UnityEngine.UI;
using tuber.client.menus.prompts;
using tuber.client.prompt;
using static RootEngineProbe.NativeMenuView;
using Object = UnityEngine.Object;

namespace RootEngineProbe;

// Use sprites, fonts and button colours from the installed game's landing menu.
// No game artwork is shipped with the mod.
internal sealed class NativeMenu
{
    private readonly string lab;
    private readonly Action<string?, MatchSetup, string?> startHost;
    private readonly NativeOnlineSetupFlow setupMenu;
    private LandingPromptBehaviour? landing;
    private Graphic[] hiddenLanding = Array.Empty<Graphic>();
    private NativeLobbyFlow? lobby;
    private NativeChat? chat;
    private MatchSetup hostedSetup = new();
    private readonly Func<(ulong Id, string Name)[]> friends;
    private readonly Func<int, ulong, string> invite;
    private readonly Func<bool?> overlayEnabled;
    internal NativeMenuView View { get; }
    private readonly NativeSaveMenu saves;
    private bool playing;
    private bool hosting;
    private bool waitingForPlayers;
    private float nextFind;
    private float nextReadiness;
    private string? reportedInteractive;
    private string? failure;
    private NativeMatchMenu? matchMenu;
    public string Screen { get; private set; } = "";
    public bool IsPlaying => playing;
    public void AttachMatch(PrivateClient client, Func<SeatStatus[]> roster, Func<int, bool>? release, Action returnHome)
    {
        PrivatePlaytestContent.Install();
        matchMenu = new(this, client, roster, release, returnHome);
        chat?.Dispose();
        chat = new NativeChat(client.SendChat);
        client.ChatChanged = chat.Apply;
        client.JoinMetadata = new()
        {
            ["OwnedProducts"] = tuber.canis.PackerUtils.EnumCollectionToInt32HexString(tuber_canis.data.TuberIAPUtilities.OwnedProducts()),
            ["clientVersion"] = Application.version, ["clientPlatform"] = Application.platform.ToString()
        };
        lobby = new(client.LobbyCommand, returnHome, chat.Attach);
        client.LobbyRejected = lobby.RejectJoin;
        client.LobbyChanged = response =>
        {
            hostedSetup = client.Setup;
            hosting = client.Seat == 1;
            waitingForPlayers = true;
            if (Screen == "connecting") LobbyToolbar();
            lobby.Apply(response);
        };
        client.LobbyStarted = () => { waitingForPlayers = false; lobby.Dispose(); Connecting("Starting the match…", "Opening the board."); };
    }
    private void LobbyToolbar()
    {
        Begin(false, "lobby");
        if (hosting && Enumerable.Range(1, 5).Any(hostedSetup.IsHumanSeat))
            View.Button("Invite friends", -325, 10, 240, 54, Seats, right: true);
    }
    public void ReturnToBoard() => Toolbar();
    public void ShowLanding()
    {
        // The original landing prompt stays on the menu stack under the
        // waiting room. Pushing a second one leaves its logo over the next setup.
        var existing = landing != null;
        Reset();
        if (existing) return;
        var prompt = new LandingPrompt(Array.Empty<string>());
        dwd.core.commands.CommandExecutor.Get().Execute(new tuber.client.prompt.commands.DisplayTuberPrompt(
            TuberModalScope.Menus, prompt.Cast<dwd.core.ui.prompt.prompts.IPrompt>(), new TuberPromptDisplayData(false, true)));
    }
    public void Reset()
    {
        Destroy(); Screen = ""; landing = null; chat = null; lobby = null; matchMenu = null;
        playing = false; hosting = false; waitingForPlayers = false; failure = null; nextFind = 0;
        reportedInteractive = null;
    }
    public void InviteSeat(int seat) => Friends(seat, friends(), 0);

    public NativeMenu(string lab, Action<string?, MatchSetup, string?> startHost, Func<(ulong, string)[]> friends, Func<int, ulong, string> invite, Func<bool?> overlayEnabled)
    {
        this.lab = lab; this.startHost = startHost; this.friends = friends; this.invite = invite;
        this.overlayEnabled = overlayEnabled;
        View = new NativeMenuView(error => Error(error));
        saves = new NativeSaveMenu(this, Path.GetFullPath(Path.Combine(lab, "..")), name => Host(name));
        setupMenu = new(result => Host(null, initialization: Canis.json.JSON.ToJSON(result, false)), Home);
    }
    public void SetHostedSetup(MatchSetup setup) => hostedSetup = setup;

    public void Update(float now)
    {
        matchMenu?.Update(now);
        chat?.Update();
        setupMenu.Update();
        saves.Update();
        UpdateToolbarVisibility();
        ReportReadiness(now);
        if (View.Root != null || now < nextFind) return;
        nextFind = now + .25f;
        // Dismissing a native lobby starts its close animation. Its header,
        // hit targets and character scene can remain live for several frames.
        if (Object.FindObjectOfType<WaitingForPlayersPromptBehaviour>() != null ||
            Object.FindObjectOfType<ConfigureGameScenePromptBehaviour>() != null) return;
        landing = Object.FindObjectOfType<LandingPromptBehaviour>();
        if (landing == null) return;
        var source = landing.navigationButtons.FirstOrDefault(button => button.GetComponentInChildren<TMP_Text>(true) != null);
        if (source == null) return;
        var label = source.GetComponentInChildren<TMP_Text>(true);
        var image = source.targetGraphic.TryCast<Image>() ?? source.GetComponentInChildren<Image>(true);
        if (image == null || label == null) throw new InvalidOperationException("Root's menu artwork could not be loaded. Close Root and reopen the launcher.");
        View.Mount(image.sprite, label.font);
        foreach (var button in landing.GetComponentsInChildren<Button>(true))
            if (!button.name.Contains("Settings", StringComparison.Ordinal)) button.gameObject.SetActive(false);
        Home();
        if (failure is { } error) Error(error);
    }

    private void ReportReadiness(float now)
    {
        if (Environment.GetEnvironmentVariable("ROOT_FRIENDS_LAUNCHER") == "1" || now < nextReadiness) return;
        nextReadiness = now + 0.25f;
        var interactive = "";
        var events = UnityEngine.EventSystems.EventSystem.current;
        if (events != null && View.Page is { } page && page.activeInHierarchy && page.GetComponentInChildren<Button>() is { } button)
        {
            var rect = button.GetComponent<RectTransform>();
            var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            var pointer = new UnityEngine.EventSystems.PointerEventData(events) { position = point };
            var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            events.RaycastAll(pointer, hits);
            if (hits.Count > 0 && hits[0].gameObject.transform.IsChildOf(page.transform)) interactive = Screen;
        }
        if (interactive == reportedInteractive) return;
        reportedInteractive = interactive;
        File.WriteAllText(Path.Combine(lab, "native-menu-interactive"), interactive);
        if (interactive != "") File.WriteAllText(Path.Combine(lab, "native-menu-ready"), "ready");
    }

    public void Home()
    {
        Begin(false, "home");
        View.Art("S_frm_Dialog_Header", 30, 275, 368, 78, new Color(.32f, .31f, .40f));
        View.Text("Six Player", 36, 280, 354, 65, 38, face: Face.Title, color: Cream);
        View.Button("Host a game", 30, 366, 368, 72, ShowSetup,
            Style.Primary, icon: "S_icon_MapLeaf");
        View.Button("Join friends", 30, 449, 368, 72, Waiting, icon: "S_icon_FriendInvInc");
        View.Button("Resume a game", 30, 532, 368, 72, saves.Open, icon: "S_icon_Save");
        View.Button("Quit game", 30, 707, 240, 62, Application.Quit, Style.Quiet);
        View.Button("Get updates", -302, 707, 272, 62, () => Application.OpenURL("https://github.com/AugusDogus/root/releases"),
            Style.Quiet, right: true);
    }

    private void ShowSetup()
    {
        Begin(false, "setup");
        // Root animates the outgoing menu after the setup UI has appeared.
        // Suppress only its graphics and leave its prompt lifecycle intact.
        if (landing != null)
        {
            hiddenLanding = landing.GetComponentsInChildren<Graphic>().Where(graphic => graphic.enabled).ToArray();
            foreach (var graphic in hiddenLanding) graphic.enabled = false;
        }
        setupMenu.Show();
    }

    private void RestoreLanding()
    {
        foreach (var graphic in hiddenLanding)
            if (graphic != null) graphic.enabled = true;
        hiddenLanding = Array.Empty<Graphic>();
    }

    private void Host(string? save, MatchSetup? setup = null, string? initialization = null)
    {
        Connecting(save is null ? "Creating your lobby…" : "Resuming your game…", "Preparing your private host.");
        startHost(save, setup ?? new MatchSetup(), initialization);
    }

    private void Waiting()
    {
        Dialog("join", "Join friends", 790, 165, 635, "S_icon_FriendInvInc");
        View.Text("Waiting for a Steam invitation", 308, 298, 664, 55, 30, face: Face.Bold);
        View.Text("Ask the host to invite you, then select Join in Steam.\nLeave Root open so it can take you to your seat.",
            305, 365, 670, 108, 26);
        View.Button("Back", 475, 518, 330, 65, Home);
    }

    public void Connecting(string title, string detail, Action? returnHome = null)
    {
        if (View.Root == null) return;
        Dialog("connecting", title, 830, 222, returnHome is null ? 550 : 620);
        View.Text(detail, 295, 338, 690, 125, 26);
        if (returnHome is not null) View.Button("Return to menu", 460, 501, 360, 62, returnHome);
    }

    public void Playing(bool isHost)
    {
        if (playing) return;
        // Root keeps this curtain's raycast blocker active during board loading.
        // Wait for it to close before exposing interactive match controls.
        if (GameObject.Find("P_ui_PlaymatLoadingCurtain(Clone)") != null) return;
        playing = true;
        hosting = isHost;
        Toolbar();
        if (Environment.GetEnvironmentVariable("ROOT_FRIENDS_LAUNCHER") != "1")
            File.WriteAllText(Path.Combine(lab, "native-board-settings.json"), System.Text.Json.JsonSerializer.Serialize(new
            {
                map = (int)tuber.client.match.commands.LoadBoard.CurrentlyLoadedBoardMapLayout(),
                setup = hostedSetup
            }));
    }

    private void Toolbar()
    {
        if (!playing) { LobbyToolbar(); return; }
        Begin(false, "playing");
        if (matchMenu is { } controls) View.Button("Match", -441, 13, 164, 54, controls.Show, right: true);
        UpdateToolbarVisibility();
    }

    private void UpdateToolbarVisibility()
    {
        if (Screen != "playing" || View.Page is not { } page) return;
        // Root's prompt scopes include selection, combat, information, settings,
        // and loading curtains. Keep private controls out of all those overlays.
        var covered = Object.FindObjectsOfType<TuberPrompter>().Any(prompter =>
        {
            if (!prompter.IsPrompting) return false;
            var scopes = prompter.GetScopes();
            for (var index = 0; index < scopes.Count; index++)
                if (scopes[index] >= TuberModalScope.PlaymatShop) return true;
            return false;
        });
        if (page.activeSelf == covered) page.SetActive(!covered);
    }

    private void Seats()
    {
        Dialog("seats", "Invite Steam friends", 820, 50, 750, "S_icon_FriendInvSent");
        View.Text("Choose a seat for your friend.", 300, 140, 680, 45, 24);
        for (var index = 0; index < 5; index++)
        {
            var seat = index + 2;
            if (!hostedSetup.IsHumanSeat(seat - 1)) continue;
            View.Button(hostedSetup.Factions[seat - 1] == 4 ? $"Open seat {seat}" : MatchSetup.FactionName(hostedSetup.Factions[seat - 1]),
                380, 195 + index * 72, 520, 60, () => Friends(seat, friends(), 0));
        }
        View.Button(playing ? "Back to game" : "Back to lobby", 460, 675, 360, 60, Toolbar);
    }

    private void Friends(int seat, (ulong Id, string Name)[] people, int offset)
    {
        var heading = hostedSetup.Factions[seat - 1] == 4 ? $"Invite to seat {seat}" : $"Invite as {MatchSetup.FactionName(hostedSetup.Factions[seat - 1])}";
        Dialog("friends", heading, 860, 42, 758, "S_icon_FriendInvSent");
        View.Text("Your friend needs to have Six Player open.", 300, 140, 680, 50, 23);
        if (people.Length == 0) View.Text("No Steam friends found. Check Steam and try again.", 300, 240, 680, 110, 25);
        for (var index = offset; index < Math.Min(offset + 5, people.Length); index++)
        {
            var person = people[index];
            View.Button(person.Name, 344, 200 + (index - offset) * 70, 592, 60, () => InvitationResult(invite(seat, person.Id)), Style.Row, id: $"Friend {index + 1}");
        }
        Paging(offset, people.Length, next => Friends(seat, people, next));
        View.Button("Back", 460, 675, 360, 60, Seats);
    }

    private void InvitationResult(string result)
    {
        Dialog("invitation-result", "Steam invitation", 820, 115, 695, "S_icon_FriendInvSent");
        View.Text(result, 280, 240, 720, 180, 28);
        View.Button("Invite another friend", 420, 475, 440, 65, Seats);
        View.Button(playing ? "Back to game" : "Back to lobby", 460, 580, 360, 60, Toolbar);
    }

    public void Notice(string title, string message)
    {
        Dialog("notice", title, 960, 100, 710, "S_icon_Info");
        View.Text(message, 200, 230, 880, 260, 24);
        View.Button(playing ? "Back to game" : waitingForPlayers ? "Back to lobby" : "Back to menu", 460, 600, 360, 62,
            playing || waitingForPlayers ? Toolbar : Home);
    }

    public void Error(string message, Action? reconnect = null, Action? returnHome = null)
    {
        failure = message;
        if (View.Root == null) return;
        Dialog("error", "Could not continue", 940, 56, 755, "S_icon_Info");
        View.Text(message, 240, 175, 800, 238, 25);
        if (reconnect is not null) View.Button("Reconnect", 460, 440, 360, 62, reconnect, Style.Primary);
        if (returnHome is not null) View.Button("Return to menu", 460, 522, 360, 62, returnHome);
        DiagnosticsButton(250, 618);
        View.Button("Quit game", 670, 618, 360, 55, Application.Quit);
    }

    internal void DiagnosticsButton(float x, float y)
    {
        TMP_Text? confirmation = null;
        View.Button("Copy diagnostics", x, y, 360, 55, () =>
        {
            var report = SupportDiagnostics.Create(Application.platform.ToString(),
                Application.version, Application.unityVersion, UnityEngine.Screen.width, UnityEngine.Screen.height, playing, hosting, Screen, overlayEnabled());
            GUIUtility.systemCopyBuffer = report;
            if (Environment.GetEnvironmentVariable("ROOT_FRIENDS_LAUNCHER") != "1")
                File.WriteAllText(Path.Combine(lab, "diagnostics-copy-verified"), (GUIUtility.systemCopyBuffer == report).ToString());
            if (confirmation != null) confirmation.text = "Copied. Paste this when reporting the problem.";
        });
        confirmation = View.Text("No saves, chat, or invitation details are copied.", x - 25, y + 57, 410, 32, 16);
    }

    private void Paging(int offset, int count, Action<int> select)
    {
        if (offset > 0) View.Button("Previous", 380, 575, 245, 55, () => select(offset - 5));
        if (offset + 5 < count) View.Button("Next", 655, 575, 245, 55, () => select(offset + 5));
    }

    internal void Begin(bool dim, string screen)
    {
        if (screen == "home") RestoreLanding();
        Screen = screen;
        if (Environment.GetEnvironmentVariable("ROOT_FRIENDS_LAUNCHER") != "1")
            File.WriteAllText(Path.Combine(lab, "native-menu-screen"), screen);
        View.Begin(dim);
    }

    internal void Dialog(string screen, string heading, float width, float top, float bottom, string? icon = null)
    {
        Begin(true, screen);
        View.Panel(heading, width, top, bottom, icon);
    }

    public void Destroy() { chat?.Dispose(); lobby?.Dispose(); RestoreLanding(); View.Destroy(); }
}
