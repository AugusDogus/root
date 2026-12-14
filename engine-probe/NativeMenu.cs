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
    private readonly bool playerLaunch = Environment.GetEnvironmentVariable("ROOT_FRIENDS_LAUNCHER") == "1";
    private readonly NativeModalScopes modals = new();
    private readonly NativeMenuNavigation navigation = new();
    private readonly ProtonWindow? window = ProtonWindow.Create();
    private GameObject? navigationHint;
    private readonly Action<string?, MatchSetup, string?> startHost;
    private readonly NativeOnlineSetupFlow setupMenu;
    private LandingPromptBehaviour? landing;
    private Graphic[] hiddenLanding = Array.Empty<Graphic>();
    private NativeLobbyFlow? lobby;
    private NativeChat? chat;
    private MatchSetup hostedSetup = new();
    private NativeInvitationMenu? invitations;
    private bool inviteVisible;
    private readonly Func<SteamInvitations?> steam;
    private (string Screen, int Activations, float Deadline, Action Back)? openingOverlay;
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
    public void AttachMatch(PrivateClient client, HostTable? host, Action returnHome)
    {
        PrivatePlaytestContent.Install();
        invitations = host is null ? null : new(this, host, client);
        chat?.Dispose();
        chat = new NativeChat(client.SendChat);
        matchMenu = new(this, client, host, chat, returnHome);
        client.ChatChanged = chat.Apply;
        client.JoinMetadata = new()
        {
            ["OwnedProducts"] = tuber.canis.PackerUtils.EnumCollectionToInt32HexString(tuber_canis.data.TuberIAPUtilities.OwnedProducts()),
            ["clientVersion"] = Application.version, ["clientPlatform"] = Application.platform.ToString()
        };
        lobby = new(client.LobbyCommand, returnHome, chat.Attach, () => host?.GuestsPresent() == true);
        client.LobbyRejected = lobby.RejectJoin;
        client.LobbyChanged = response =>
        {
            hostedSetup = client.Setup;
            hosting = client.Seat == 1;
            waitingForPlayers = true;
            if (Screen == "connecting" || Screen == "lobby" && inviteVisible != (invitations?.Available == true))
                LobbyToolbar();
            lobby.Apply(response);
            if (Screen == "releasing" && response.TryGetProperty("releasedSeat", out var released) &&
                released.ValueKind == System.Text.Json.JsonValueKind.Number && released.TryGetInt32(out var seat))
                invitations?.Choose(seat + 1);
        };
        client.LobbyStarted = () => { waitingForPlayers = false; lobby.Dispose(); Connecting("Starting the match…", "Opening the board."); };
    }
    private void LobbyToolbar()
    {
        Begin(false, "lobby");
        inviteVisible = invitations?.Available == true;
        if (inviteVisible && invitations is { } panel)
            View.Button("Invite friends", -325, 10, 240, 54, panel.Seats, right: true);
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
        reportedInteractive = null; openingOverlay = null;
        invitations = null; inviteVisible = false;
    }
    public void InviteSeat(int seat) => invitations?.Choose(seat);

    public NativeMenu(string lab, Action<string?, MatchSetup, string?> startHost, Func<SteamInvitations?> steam)
    {
        this.lab = lab; this.startHost = startHost;
        this.steam = steam;
        View = new NativeMenuView(error => Error(error));
        saves = new NativeSaveMenu(this, Path.GetFullPath(Path.Combine(lab, "..")), name => Host(name));
        setupMenu = new(result => Host(null, initialization: Canis.json.JSON.ToJSON(result, false)), ShowLanding);
    }
    public void SetHostedSetup(MatchSetup setup) => hostedSetup = setup;

    public void Update(float now)
    {
        window?.Update();
        matchMenu?.Update(now);
        using (NativeFrameProfile.Active?.Measure("chat"))
            chat?.Update(playing);
        setupMenu.Update();
        saves.Update();
        UpdateToolbarVisibility();
        if (openingOverlay is { } request && (request.Screen != Screen || steam()?.OverlayActivations != request.Activations))
            openingOverlay = null;
        if (openingOverlay is { } waiting && Time.realtimeSinceStartup >= waiting.Deadline)
            OverlayHelp(waiting.Back);
        using (NativeFrameProfile.Active?.Measure("menu input"))
            if (View.Page is { } page && openingOverlay is null && steam()?.OverlayActive != true)
                navigation.Update(Screen, page, playerLaunch ? null : NativeUiAuditProbe.TakeController());
        if (Screen == "home" && navigationHint != null && navigationHint.activeSelf != navigation.Focused)
            navigationHint.SetActive(navigation.Focused);
        using (NativeFrameProfile.Active?.Measure("lab readiness"))
            ReportReadiness(now);
        if (View.Root != null || now < nextFind) return;
        nextFind = now + .25f;
        // Dismissing a native lobby starts its close animation. Its header,
        // hit targets and character scene can remain live for several frames.
        if (Object.FindObjectOfType<WaitingForPlayersPromptBehaviour>() != null ||
            Object.FindObjectOfType<ConfigureGameScenePromptBehaviour>() != null) return;
        landing = ReadyLanding();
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
        if (playerLaunch)
        {
            // Release the launcher's early-exit observer once the menu exists.
            // A missing acknowledgement must not prevent the player from playing.
            try { File.WriteAllText(Path.Combine(lab, "native-menu-ready"), "ready"); }
            catch (Exception issue) when (issue is IOException or UnauthorizedAccessException)
            { Debug.LogWarning($"Could not signal menu readiness to the launcher: {issue.Message}"); }
        }
        if (failure is { } error) Error(error);
    }

    // The prompt can exist several frames before its background has
    // loaded. Use the same scene readiness check as Root's opening animation.
    internal static LandingPromptBehaviour? ReadyLanding()
    {
        var menu = Object.FindObjectOfType<LandingPromptBehaviour>();
        if (menu == null || menu.Prompt?.SceneLoaded != true ||
            menu.GetComponent<LandingPromptAnims>() is { } animations && !animations.sceneLoaded(animations.requiredScene))
            return null;
        return menu;
    }

    private void ReportReadiness(float now)
    {
        if (playerLaunch || now < nextReadiness) return;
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
        var hint = View.Art("S_frm_Dialog_Header", 298, 705, 652, 66, new Color(.2f, .14f, .09f, .94f));
        var label = View.Text("View or F6 opens Lineup, Invite friends and Match.", 315, 708, 618, 58,
            23, face: Face.Bold, color: Cream);
        label.transform.SetParent(hint.transform, false);
        label.rectTransform.anchoredPosition = new Vector2(17, -3);
        navigationHint = hint.gameObject;
        navigationHint.SetActive(false);
    }

    private void ShowSetup()
    {
        // Root animates the outgoing menu after the setup UI has appeared.
        // Suppress only its graphics and leave its prompt lifecycle intact.
        if (landing != null)
        {
            hiddenLanding = landing.GetComponentsInChildren<Graphic>().Where(graphic => graphic.enabled).ToArray();
            foreach (var graphic in hiddenLanding) graphic.enabled = false;
        }
        setupMenu.Show();
        SetupToolbar();
    }

    internal void SetupToolbar()
    {
        Begin(false, "setup");
        View.Button("Lineup", -303, 33, 270, 70, () =>
        {
            if (setupMenu.Current is { } prompt) new NativeLineupMenu(this).Open(prompt);
        }, icon: "S_icon_RandomFactions", right: true);
        UpdateToolbarVisibility();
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
        View.Button("Steam friends", 305, 518, 325, 65, () => OpenFriends(Waiting), Style.Primary);
        View.Button("Back", 650, 518, 325, 65, Home);
    }

    internal void OpenFriends(Action back)
    {
        if (openingOverlay is not null) return;
        if (playerLaunch && steam() is { } friends)
        {
            var before = friends.OverlayActivations;
            if (friends.RequestFriendsOverlay())
            {
                openingOverlay = (Screen, before, Time.realtimeSinceStartup + 5, back);
                return;
            }
        }
        OverlayHelp(back);
    }

    private void OverlayHelp(Action back)
    {
        openingOverlay = null;
        Dialog("overlay-help", "Steam friends", 880, 145, 655, "S_icon_FriendInvInc");
        View.Text("The Steam overlay didn’t open.", 260, 267, 760, 58, 31, face: Face.Bold);
        View.Text("Keep Root open and switch to Steam. Open Friends & Chat to find your invitation.\n\nFor the overlay, enable it in Steam and open Root Six Player from your Steam Library.",
            274, 334, 732, 178, 25);
        View.Button("Back", 466, 545, 348, 63, back);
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
        if (!playerLaunch)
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
        if (matchMenu is { } controls)
        {
            // Same dimensions, spacing and right edge as Root's four HUD
            // buttons. Leave the selection ribbon and card animations clear.
            View.ActionArea("Match", -319, 9, 59, 59, controls.Show, Style.Toolbar, right: true);
            View.Icon("S_icon_PlayerIcon", -311, 17, 43, right: true);
        }
        UpdateToolbarVisibility();
    }

    private void UpdateToolbarVisibility()
    {
        using var profile = NativeFrameProfile.Active?.Measure("toolbar");
        if (Screen is not ("playing" or "setup" or "lobby") || View.Page is not { } page) return;
        if (Screen == "setup" && setupMenu.Current is null)
        {
            if (page.activeSelf) page.SetActive(false);
            return;
        }
        // Root's prompt scopes include selection, combat, information, settings,
        // and loading curtains. Keep private controls out of all those overlays.
        var minimum = Screen == "playing" ? TuberModalScope.PlaymatTutorials : TuberModalScope.MenusModals;
        var covered = modals.Covered(minimum);
        if (page.activeSelf == covered) page.SetActive(!covered);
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
                Application.version, Application.unityVersion, UnityEngine.Screen.width, UnityEngine.Screen.height, playing, hosting, Screen,
                steam()?.OverlayEnabled, steam()?.OverlayActivations > 0);
            GUIUtility.systemCopyBuffer = report;
            if (!playerLaunch)
                File.WriteAllText(Path.Combine(lab, "diagnostics-copy-verified"), (GUIUtility.systemCopyBuffer == report).ToString());
            if (confirmation != null) confirmation.text = "Copied. Paste this when reporting the problem.";
        });
        confirmation = View.Text("No saves, chat, or invitation details are copied.", x - 25, y + 57, 410, 32, 16);
    }

    internal void Begin(bool dim, string screen)
    {
        if (screen == "home") RestoreLanding();
        modals.Invalidate();
        NativeMenuNavigation.SetModal(dim);
        Screen = screen;
        if (!playerLaunch)
            File.WriteAllText(Path.Combine(lab, "native-menu-screen"), screen);
        View.Begin(dim);
    }

    internal void Dialog(string screen, string heading, float width, float top, float bottom, string? icon = null)
    {
        Begin(true, screen);
        View.Panel(heading, width, top, bottom, icon);
    }

    public void Destroy()
    {
        NativeMenuNavigation.SetModal(false);
        navigation.Reset();
        chat?.Dispose();
        lobby?.Dispose();
        RestoreLanding();
        View.Destroy();
    }
}
