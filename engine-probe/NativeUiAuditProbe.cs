using System.Text.Json;
using dwd.core.match;
using lib.src.match.prompt.behaviours;
using tuber.client.match.behaviours;
using tuber.client.match.prompt.prompts;
using tuber.client.menus.prompts;
using tuber.client.prompt;
using tuber.client.prompt.commands;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using SettingsPromptBehaviour = tuber.client.match.prompt.behaviours.SettingsPromptBehaviour;

namespace RootEngineProbe;

// Development-only presentation probes for the isolated test client.
internal static class NativeUiAuditProbe
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static SelectAPlayerPrompt? selection;
    private static Lib.src.match.prompt.prompts.RiverfolkSetPricesPrompt? priceSelection;
    private static int sequence;
    private static string? error;
    private static InControl.InputDevice? controller;

    public static InControl.InputDevice? TakeController()
    {
        var next = controller;
        controller = null;
        return next;
    }

    public static void Update(string output)
    {
        var command = Path.Combine(output, "ui-audit-command.json");
        // Full scene inventories and button raycasts belong to requests. Idle
        // frames, pointer holds and animation waits only need a frame number.
        if (!File.Exists(command)) return;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(command));
            File.Delete(command);
            Execute(document.RootElement, output);
            error = null;
        }
        catch (Exception exception) { File.Delete(command); error = exception.ToString(); }
        sequence++;
        var info = Object.FindObjectOfType<PlayerInformationPromptBehaviour>();
        var selector = Object.FindObjectOfType<SelectAPlayerPromptBehaviour>();
        var prices = Object.FindObjectOfType<Lib.src.match.prompt.behaviours.RiverfolkSetPricesPromptBehaviour>();
        var items = Object.FindObjectOfType<tuber.client.match.prompt.behaviours.VagabondItemSelectPromptBehaviour>();
        var menu = GameObject.Find("Root Six Player Menu");
        var waiting = Object.FindObjectOfType<WaitingForPlayersPromptBehaviour>();
        var buttons = menu?.GetComponentsInChildren<Button>().ToArray() ?? Array.Empty<Button>();
        var store = Object.FindObjectOfType<dwd.iap.store.IAPStoreBehaviour>();
        var snapshot = new
        {
            sequence, error, frame = Time.renderedFrameCount, width = Screen.width, height = Screen.height,
            platform = dwd.core.platformdependent.PlatformUtil.CurrentPlatformAsString,
            simulatedInvitations = HostTable.TestDirectory,
            setup = Setup(),
            lobbyFactions = PrivateClient.Active?.PendingLobby is not null ? PrivateClient.Active.Setup.Factions : null,
            waitingRoom = waiting != null,
            startTable = waiting != null && waiting.startEarlyButton.gameObject.activeInHierarchy
                ? Button(waiting.startEarlyButton) : null,
            setupScene = Object.FindObjectOfType<tuber.client.menus.prompts.ConfigureGameScenePromptBehaviour>() != null,
            landingPrompts = Object.FindObjectsOfType<tuber.client.menus.prompts.LandingPromptBehaviour>()
                .Select(landing => new
                {
                    sceneLoaded = landing.Prompt?.SceneLoaded,
                    ready = landing.GetComponent<LandingPromptAnims>() is not { } animation ||
                        animation.sceneLoaded(animation.requiredScene),
                    visible = landing.GetComponentsInChildren<Graphic>().Any(graphic => graphic.enabled &&
                        graphic.canvasRenderer.GetInheritedAlpha() > .01f && !graphic.canvasRenderer.cull)
                }).ToArray(),
            zoomTutorial = Object.FindObjectOfType<tuber.client.match.tutorial.TutorialEffects>()?.ShowingStrategicViewPrompt() == true,
            toolbar = Toolbar(),
            matchControls = buttons.Select(button => button.name).ToArray(),
            menuButtons = buttons.Select(button => new { button.name, bounds = Button(button) }).ToArray(),
            menuFocus = GameObject.Find("Six Player Focus")?.transform.parent?.name,
            menuLabels = menu?.GetComponentsInChildren<TMPro.TMP_Text>().Select(label => new
            {
                faction = label.name == "Lineup faction" ? label.text : null,
                label.fontSize, label.isTextOverflowing, label.isTextTruncated, label.textInfo.lineCount,
                bounds = Rectangle(label.rectTransform)
            }).ToArray(),
            settingsOpen = Object.FindObjectOfType<SettingsPromptBehaviour>() != null,
            satchels = Object.FindObjectsOfType<tuber.client.match.voodoo.VagabondSatchelLayout>()
                .Select(item => new { item.name, active = item.gameObject.activeInHierarchy,
                    position = item.transform.TryCast<RectTransform>()?.anchoredPosition.ToString(),
                    bounds = Rectangle(item.transform.TryCast<RectTransform>()),
                    drawer = Rectangle(item.transform.parent?.TryCast<RectTransform>()),
                    actions = Rectangle(item.transform.parent?.parent?.parent?.Find("ActionContainer")?.TryCast<RectTransform>()),
                    cards = item.transform.parent?.parent?.parent?.Find("Hand")?.GetComponentsInChildren<lotus.UnitView>()
                        .Where(view => view.gameObject.activeInHierarchy)
                        .Select(view => Rectangle(view.transform.TryCast<RectTransform>())).ToArray() }).ToArray(),
            itemSelection = items == null ? null : new
            {
                choices = items.Prompt.Choices.Count,
                views = items.views.Count,
                entities = Enumerable.Range(0, items.Prompt.Choices.Count).Select(index => items.Prompt.Choices[index].EntityID.ToString()).ToArray(),
                commit = Button(items.commitButton)
            },
            prices = prices == null ? null : new
            {
                rows = new[] { prices.handCardToggles, prices.riverboatsToggles, prices.mercenariesToggles }
                    .Select(row => row.Select(toggle => new { toggle.isOn, control = Button(toggle) }).ToArray()).ToArray()
            },
            pricesResolved = priceSelection?.Resolved ?? false,
            diagnosticsButton = Button(buttons.FirstOrDefault(button => button.name == "Copy diagnostics")),
            playtestProducts = PrivatePlaytestContent.Products.Select(product => new
            {
                product = product.ToString(),
                requiresPurchase = lib.data.TuberProductUtils.ProductRequiresPurchase(product),
                gameplay = tuber_canis.data.TuberIAPUtilities.UserOwnsProduct(product),
                menu = store?.UserOwnsProduct(lib.data.TuberProductUtils.ArchIDForProduct(product)) ?? false
            }).ToArray(),
            panels = Object.FindObjectsOfType<PlayerUILoader>().Select(loader => new
            {
                count = loader.currentUI.Count,
                views = Enumerable.Range(0, loader.currentUI.Count).Select(index => loader.currentUI[index]).Select(view => new { view.name, active = view.gameObject.activeInHierarchy }).ToArray()
            }).ToArray(),
            info = info == null ? null : new { count = info.currentPlayerInfoPrefabs.Count, index = info.CurrentIndex, view = info.currentShownPlayerInfo?.name,
                initialized = info.Initialized, active = info.currentShownPlayerInfo?.activeInHierarchy,
                leader = Rectangle(NativePlayerSheet.Leader(info.currentShownPlayerInfo)),
                next = Button(info.rightButton), previous = Button(info.leftButton) },
            selector = selector == null ? null : new
            {
                choices = selector.Prompt.Choices.Count,
                slots = selector.playerSlots.Where(slot => slot.gameObject.activeInHierarchy).Select(slot => new
                {
                    faction = (int)slot.faction, button = Button(slot.gameObject.GetComponentInChildren<Button>())
                }).ToArray()
            },
            selectionResolved = selection?.Resolved ?? false,
            selectionMatchesLast = selection is { Resolved: true } selected && selected.Result?.ToString() == selected.Choices[selected.Choices.Count - 1].EntityID.ToString()
        };
        var path = Path.Combine(output, "ui-audit-state.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(snapshot, JsonOptions));
        File.Move(path + ".tmp", path, true);
    }

    private static object? Setup()
    {
        var setup = Object.FindObjectOfType<ConfigureOnlineGamePromptBehaviour>();
        if (setup == null || setup.Prompt == null || setup.playerSlots.Length != 6 || setup.Prompt.PlayerSlots.Count != 6)
            return null;
        var details = Object.FindObjectOfType<ConfigureGameDetailsPromptBehaviour>();
        var picker = Object.FindObjectOfType<PlayerConfigurationPromptBehaviour>();
        return new
        {
            setup.Prompt.SceneLoaded,
            detailsOpen = details != null,
            buttons = Buttons(setup, "P_ui_MenuButtonsReset", "P_ui_MenuButtons", "P_ui_MenuButtonsBack", "GameSettingsButton"),
            settings = details == null ? null : new
            {
                buttons = Buttons(details, "Button_Confirm", "Button_Back"),
                toggles = details.GetComponentsInChildren<Toggle>()
                    .Select(toggle => new { toggle.name, toggle.isOn, bounds = Button(toggle) }).ToArray()
            },
            picker = picker == null || !picker.initialized ? null : new
            {
                picker.Prompt.MaxHumans,
                picker.Prompt.MatchConfigData.RandomFactions,
                picker.Prompt.MatchConfigData.AdvancedSetup,
                locks = picker.Prompt.PromptData.TryGetOne<tuber.client.data.PlayerSlotLockData>()?.ToString(),
                available = picker.Prompt.AvailableFactionsData.Available.data.ToArray().Select(value => (int)value).ToArray(),
                banned = picker.Prompt.AvailableFactionsData.Banned.data.ToArray().Select(value => (int)value).ToArray(),
                grids = picker.GetComponentsInChildren<GridLayoutGroup>().Select(grid => new
                {
                    grid.name, grid.constraintCount, cell = grid.cellSize.ToString(), spacing = grid.spacing.ToString(),
                    bounds = Rectangle(grid.GetComponent<RectTransform>())
                }).ToArray(),
                scrolls = picker.GetComponentsInChildren<ScrollRect>().Select(scroll => new
                {
                    scroll.name, content = scroll.content.name, viewport = Rectangle(scroll.viewport),
                    size = scroll.content.rect.ToString(), scale = scroll.content.localScale.ToString(),
                    pivot = scroll.content.pivot.ToString(), position = scroll.content.anchoredPosition.ToString(),
                    bounds = Rectangle(scroll.content)
                }).ToArray(),
                buttons = Buttons(picker),
                factions = picker.factionToggles.ToArray().Where(item => item.toggle != null && item.toggle.gameObject.activeInHierarchy)
                    .Select(item => new { name = item.faction.ToString(), item.toggle.isOn, bounds = Button(item.toggle) }).ToArray(),
                controllers = picker.playerTypeToggles.ToArray().Where(item => item.toggle != null && item.toggle.gameObject.activeInHierarchy)
                    .Select(item => new { name = item.type.ToString(), item.toggle.isOn, bounds = Button(item.toggle) }).ToArray()
            },
            slots = Enumerable.Range(0, 6).Select(index =>
            {
                var slot = setup.Prompt.PlayerSlots[index];
                var locks = slot.GetOne<tuber.client.data.PlayerSlotLockData>();
                return new
                {
                    controller = slot.GetOne<tuber.client.data.PlayerTypeData>().Type.ToString(),
                    factionId = (int?)NativeSeatCaption.Read(slot.GetOne<tuber.client.match.data.FactionData>()),
                    faction = slot.GetOne<tuber.client.match.data.FactionData>().ToString(),
                    allowed = slot.GetOne<tuber.client.match.data.AllowedRandomFactionsData>().AllowedFactions.Select(faction => (int)faction).ToArray(),
                    locks.FactionLocked, locks.PlayerTypeLocked,
                    buttons = Buttons(setup.playerSlots[index]),
                    labels = setup.playerSlots[index].GetComponentsInChildren<TMPro.TMP_Text>()
                        .Select(text => new { text.name, text.fontSize, text.isTextTruncated, text.isTextOverflowing,
                            text.textInfo.lineCount, bounds = Rectangle(text.rectTransform) }).ToArray()
                };
            }).ToArray()
        };
    }

    private static object[] Buttons(Component view, params string[] names) =>
        view.GetComponentsInChildren<Button>().Where(button => names.Length == 0 || names.Contains(button.name))
            .Select(button => new { button.name, bounds = Button(button) }).ToArray();

    private static void Execute(JsonElement command, string output)
    {
        switch (command.GetProperty("op").GetString())
        {
            case "controller":
                var key = command.GetProperty("button").GetString();
                if (!Enum.TryParse<InControl.InputControlType>(key, out var button) ||
                    button is not (InControl.InputControlType.Action1 or InControl.InputControlType.Action2 or
                        InControl.InputControlType.DPadUp or InControl.InputControlType.DPadDown or
                        InControl.InputControlType.DPadLeft or InControl.InputControlType.DPadRight or
                        InControl.InputControlType.LeftStickDown or InControl.InputControlType.View))
                    throw new InvalidDataException("Unknown test controller button.");
                // A private InControl device exercises native control edges.
                // Never attach a virtual controller to the desktop or Steam.
                var pad = new InControl.InputDevice("Six seat test");
                var control = pad.AddControl(button, button.ToString());
                control.CommitWithState(true, 1, .016f);
                if (!control.WasPressed) throw new InvalidOperationException("InControl missed the test button edge.");
                controller = pad;
                break;
            case "profile-start": NativeFrameProfile.Start(); break;
            case "profile-stop": NativeFrameProfile.Finish(output); break;
            case "hud":
                CaptureHud(output);
                break;
            case "setup-options":
                var setup = Object.FindObjectOfType<ConfigureOnlineGamePromptBehaviour>()
                    ?? throw new InvalidOperationException("Open the six-player setup first.");
                var pool = setup.Prompt.PromptData.TryGetOne<tuber.client.data.AvailableFactionsData>();
                var scene = Object.FindObjectOfType<ConfigureGameScenePromptBehaviour>();
                var metrics = new
                {
                    model = setup.Prompt.PromptData.components.ToArray().Select(component => component.GetIl2CppType().Name).ToArray(),
                    pool = pool?.Available.data.ToArray().Select(value => (int)value).ToArray(),
                    banned = pool?.Banned.data.ToArray().Select(value => (int)value).ToArray(),
                    minimum = lib.data.FactionUtils.MinimumReachForPlayerCount(6),
                    rules = MatchSetup.PlayerFactions.Select(faction =>
                    {
                        var id = (tuber_canis.data.Factions)faction.Id;
                        return new
                        {
                            faction.Id, faction.Name,
                            reach = lib.data.FactionUtils.reachForFaction.TryGetValue(id, out var value) ? value : -1,
                            conflicts = lib.data.FactionUtils.mutuallyExclusiveFactions.TryGetValue(id, out var conflicts)
                                ? conflicts.Select(value => (int)value).ToArray() : Array.Empty<int>()
                        };
                    }).ToArray(),
                    figures = scene?.playerSlots.Select(item => item.transform.localPosition.ToString()).ToArray(),
                    transforms = setup.playerSlots.Take(2).Select(slot =>
                        slot.GetComponentsInChildren<RectTransform>().Append(slot.transform.parent.GetComponent<RectTransform>())
                            .Select(item => new
                            {
                                item.name, anchorMin = item.anchorMin.ToString(), anchorMax = item.anchorMax.ToString(),
                                scale = item.localScale.ToString(), position = item.anchoredPosition.ToString(),
                                size = item.sizeDelta.ToString(), rect = item.rect.ToString(),
                                label = item.GetComponent<TMPro.TMP_Text>()?.alignment.ToString()
                            }).ToArray()).ToArray()
                };
                File.WriteAllText(Path.Combine(output, "setup-options.json"), JsonSerializer.Serialize(metrics, JsonOptions));
                break;
            case "theme":
                // Only names and measurements, never texture or font data.
                var theme = new
                {
                    fonts = Resources.FindObjectsOfTypeAll<TMPro.TMP_FontAsset>().Select(font => font.name).Distinct().ToArray(),
                    sprites = Resources.FindObjectsOfTypeAll<Sprite>().Select(sprite => new
                    {
                        sprite.name, sprite.rect.width, sprite.rect.height, border = sprite.border.ToString()
                    }).ToArray()
                };
                File.WriteAllText(Path.Combine(output, "ui-theme.json"), JsonSerializer.Serialize(theme, JsonOptions));
                break;
            case "show-satchels":
                foreach (var toggle in Object.FindObjectsOfType<tuber.client.match.ui.VagabondSatchelToggle>())
                    toggle.Event_ToggleShown(true);
                break;
            case "settings":
                dwd.core.commands.CommandExecutor.Get().Execute(new tuber.client.menus.commands.RunSettingsFlow(SettingsPromptTab.General));
                break;
            case "native-resign":
                Object.FindObjectOfType<SettingsPromptBehaviour>().Event_ResignGame();
                break;
            case "connection-lost":
                if (PrivateClient.Active is not { } disconnected) throw new InvalidOperationException("No private client.");
                disconnected.ReplaceTransport(_ => Task.FromException<JsonElement>(new IOException("Simulated host disconnect.")));
                break;
            case "menu-button":
                GameObject.Find("Root Six Player Menu").GetComponentsInChildren<Button>()
                    .Single(button => button.name == command.GetProperty("name").GetString()).onClick.Invoke();
                break;
            case "take-first-item":
                var items = Object.FindObjectOfType<tuber.client.match.prompt.behaviours.VagabondItemSelectPromptBehaviour>()
                    ?? throw new InvalidOperationException("No item selection is open.");
                items.Prompt.SetSelected(items.Prompt.Choices[0].EntityID, true);
                items.Event_CommitSelection();
                break;
            case "capture": break;
            case "back-to-board":
                var menu = GameObject.Find("Root Six Player Menu");
                if (menu == null) throw new InvalidOperationException("The private match menu is missing.");
                menu.GetComponentsInChildren<Button>().Single(button => button.name == "Back to game").onClick.Invoke();
                break;
            case "resize":
                // Use Root's confirmation hook so its normal timeout does not
                // revert the test resolution while another dialog is open.
                var watcher = Object.FindObjectOfType<tuber.client.menus.TuberWatchForScreenSettingsChanged>();
                if (watcher == null) throw new InvalidOperationException("Root's screen settings watcher is missing.");
                watcher.AutoConfirmNextScreenChange();
                Screen.SetResolution(command.GetProperty("width").GetInt32(), command.GetProperty("height").GetInt32(), false);
                break;
            case "info-open":
                Object.FindObjectsOfType<tuber.client.match.ui.PlayerInformationButton>()
                    .First(button => button.gameObject.activeInHierarchy).Event_ShowInformation();
                break;
            case "info-next": Object.FindObjectOfType<PlayerInformationPromptBehaviour>().Event_Increment(); break;
            case "info-close": Object.FindObjectOfType<PlayerInformationPromptBehaviour>().Prompt.Dismiss(); break;
            case "prices-open":
                var current = new Il2CppSystem.Collections.Generic.Dictionary<tuber_canis.data.RiverfolkService, int>();
                foreach (var service in new[] { tuber_canis.data.RiverfolkService.HandCard, tuber_canis.data.RiverfolkService.Riverboats, tuber_canis.data.RiverfolkService.Mercenaries })
                    current.Add(service, 2);
                var required = new Il2CppSystem.Collections.Generic.List<Il2CppSystem.Collections.Generic.KeyValuePair<tuber_canis.data.RiverfolkService, int>>();
                // Native SetRiverfolkPricesCommand supplies this lookup flavor.
                var priceTags = new Il2CppSystem.Collections.Generic.List<string>();
                priceTags.Add("RiverfolkSetPrices");
                priceSelection = new Lib.src.match.prompt.prompts.RiverfolkSetPricesPrompt(new dwd.core.data.composition.DataComposition(
                    new dwd.core.data.composition.DataComponent[] { new dwd.core.data.composition.BasicName("Set service prices") }),
                    current.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<Il2CppSystem.Collections.Generic.KeyValuePair<tuber_canis.data.RiverfolkService, int>>>(),
                    required.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<Il2CppSystem.Collections.Generic.KeyValuePair<tuber_canis.data.RiverfolkService, int>>>(),
                    priceTags.Cast<Il2CppSystem.Collections.Generic.IEnumerable<string>>());
                dwd.core.commands.CommandExecutor.Get().Execute(new DisplayTuberPrompt(TuberModalScope.PlayerInfo,
                    priceSelection.Cast<dwd.core.ui.prompt.prompts.IPrompt>(), new TuberPromptDisplayData(true, true)));
                break;
            case "prices-close": Object.FindObjectOfType<Lib.src.match.prompt.behaviours.RiverfolkSetPricesPromptBehaviour>().Event_Resolve(); break;
            case "select-open":
                var entities = Object.FindObjectOfType<TuberEntitiesProvider>().TuberEntities;
                var choices = new Il2CppSystem.Collections.Generic.List<EntityComponent>();
                for (var index = 0; index < entities.AllPlayers.Count; index++) choices.Add(entities.AllPlayers[index]);
                selection = new SelectAPlayerPrompt(new dwd.core.data.composition.DataComposition(), choices, true,
                    new Il2CppSystem.Collections.Generic.List<string>().Cast<Il2CppSystem.Collections.Generic.IEnumerable<string>>());
                var display = new DisplayTuberPrompt(TuberModalScope.PlayerInfo,
                    selection.Cast<dwd.core.ui.prompt.prompts.IPrompt>(), new TuberPromptDisplayData(true, true));
                dwd.core.commands.CommandExecutor.Get().Execute(display);
                break;
            default: throw new InvalidDataException("Unknown UI audit command.");
        }
    }

    // This more expensive inventory is opt-in. Record shape, never chat,
    // cards, Steam names, raw object pointers or the text of private prompts.
    private static void CaptureHud(string output)
    {
        var hud = new
        {
            width = Screen.width, height = Screen.height, frame = Time.renderedFrameCount,
            cardPreviews = Object.FindObjectsOfType<tuber.client.moz.CardMoz>()
                .Count(preview => preview.MozActive && preview.mozContainerInstance != null &&
                    preview.mozContainerInstance.activeInHierarchy),
            controls = Object.FindObjectsOfType<Selectable>().Where(control => control.GetComponentInParent<Canvas>() != null)
                .Select(control => new
                {
                    control.name, parent = control.transform.parent?.name,
                    order = control.GetComponentInParent<Canvas>().sortingOrder,
                    group = control.transform.parent?.parent?.name, bounds = Button(control)
                }).ToArray(),
            labels = Object.FindObjectsOfType<TMPro.TMP_Text>().Where(Visible)
                .Select(label => new
                {
                    label.name, parent = label.transform.parent?.name, group = label.transform.parent?.parent?.name,
                    label.fontSize, label.isTextTruncated, label.isTextOverflowing, label.textInfo.lineCount,
                    bounds = Rectangle(label.rectTransform),
                    container = Rectangle(label.transform.parent?.TryCast<RectTransform>())
                }).ToArray(),
            players = Object.FindObjectsOfType<tuber.client.match.ui.PlayerInformationButton>()
                .Select(info => new
                {
                    info.name, info.PromptIndex, parent = info.transform.parent?.name,
                    seat = SeatFor(info),
                    bounds = Rectangle(info.transform.TryCast<RectTransform>()),
                    button = Button(info.GetComponent<Selectable>())
                }).ToArray(),
            logs = Object.FindObjectsOfType<tuber.client.match.ui.TuberActionLog>()
                .Select(log => new
                {
                    log.name, bounds = Rectangle(log.transform.TryCast<RectTransform>()),
                    log.expanded, log.initialized, total = log.gameLogs?.Count,
                    content = Rectangle(log.logContainer),
                    bar = Rectangle(log.scrollbar?.transform.TryCast<RectTransform>()),
                    scrollValue = log.scrollbar?.value, scrollSize = log.scrollbar?.size,
                    entries = log.GetComponentsInChildren<tuber.client.match.ui.TuberActionLogEntry>().Length,
                    rows = log.expanded ? HistoryRows(log) : null,
                    layout = log.expanded ? Layout(log) : null,
                    scrolls = log.GetComponentsInChildren<ScrollRect>().Select(scroll =>
                        new { viewport = Rectangle(scroll.viewport), content = Rectangle(scroll.content) }).ToArray()
                }).ToArray(),
            chats = Object.FindObjectsOfType<lotus.ChatView>()
                .Select(view => new
                {
                    view.name, view.panelCollapsed,
                    messages = view.chatProvider?.Messages?.Count,
                    paper = Rectangle(view.transform.Find("Panel/PaperBacker")?.TryCast<RectTransform>()),
                    layout = view.panelCollapsed ? null : Layout(view)
                }).ToArray()
        };
        File.WriteAllText(Path.Combine(output, "hud.json"), JsonSerializer.Serialize(hud, JsonOptions));
    }

    // Indices and geometry are enough to verify native history order. Never
    // export the contents of a player's card, focus target or private log.
    private static object[] HistoryRows(tuber.client.match.ui.TuberActionLog log)
    {
        var rows = new List<object>();
        if (log.instantiatedLogEntries == null) return rows.ToArray();
        foreach (var pair in log.instantiatedLogEntries)
        {
            var entry = pair.Value?.TryCast<tuber.client.match.ui.TuberActionLogEntry>();
            if (entry == null || entry.body == null || !entry.gameObject.activeInHierarchy) continue;
            var label = entry.body;
            rows.Add(new
            {
                id = pair.Key, order = entry.transform.GetSiblingIndex(),
                bounds = Rectangle(entry.transform.TryCast<RectTransform>()),
                text = Rectangle(label.rectTransform), label.fontSize, label.isTextTruncated,
                label.isTextOverflowing, label.textInfo.lineCount, visible = Visible(label),
                inks = System.Text.RegularExpressions.Regex.Matches(label.text ?? "", @"<(?:color=)?#([a-fA-F0-9]{6})(?:[a-fA-F0-9]{2})?>")
                    .Select(match => match.Groups[1].Value).Distinct().ToArray(),
                focus = entry.focusButton != null && entry.focusButton.activeInHierarchy
                    ? Button(entry.focusButton.GetComponent<Selectable>()) : null,
                card = entry.cardMozButton != null && entry.cardMozButton.activeInHierarchy
                    ? Rectangle(entry.cardMozButton.transform.TryCast<RectTransform>()) : null,
                undone = entry.strikeThrough != null && entry.strikeThrough.activeInHierarchy
            });
        }
        return rows.ToArray();
    }

    private static int SeatFor(tuber.client.match.ui.PlayerInformationButton info)
    {
        var owner = info.parent?.data?.OwningPlayerID?.ToString();
        return PrivateClient.Active is { } client
            ? Array.FindIndex(client.Players, player => player.Account == owner) + 1 : 0;
    }

    private static object[] Layout(Component panel) => panel.GetComponentsInChildren<RectTransform>()
        .Take(110).Select(item => new
        {
            item.name, parent = item.parent?.name, bounds = Rectangle(item),
            anchorMin = item.anchorMin.ToString(), anchorMax = item.anchorMax.ToString(),
            size = item.sizeDelta.ToString(), scale = item.localScale.ToString(),
            position = item.anchoredPosition.ToString(), pivot = item.pivot.ToString(),
            components = item.GetComponents<Component>().Where(c => c != null).Select(c => c.GetIl2CppType().Name).ToArray()
        }).ToArray();

    private static bool Visible(TMPro.TMP_Text label) => label.enabled && label.textInfo.characterCount > 0 &&
        label.canvas != null && !label.canvasRenderer.cull && label.canvasRenderer.GetInheritedAlpha() > .01f;

    private static object[] Toolbar()
    {
        var root = GameObject.Find("Root Six Player Menu");
        return root == null ? Array.Empty<object>() : root.GetComponentsInChildren<Button>(true)
            .Where(button => button.name is "Invite friends" or "Match")
            .Select(button => (object)new { button.name, active = button.gameObject.activeInHierarchy, bounds = Button(button) }).ToArray();
    }

    private static object? Rectangle(RectTransform? rectangle)
    {
        if (rectangle == null) return null;
        var canvas = rectangle.GetComponentInParent<Canvas>();
        var camera = canvas?.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas?.worldCamera;
        var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
        rectangle.GetWorldCorners(corners);
        var points = corners.Select(point => RectTransformUtility.WorldToScreenPoint(camera, point)).ToArray();
        return new { left = points.Min(p => p.x), right = points.Max(p => p.x),
            bottom = points.Min(p => p.y), top = points.Max(p => p.y) };
    }

    private static object? Button(Selectable? button)
    {
        if (button == null) return null;
        var rectangle = button.GetComponent<RectTransform>();
        // The board also has world-space Selectables on 3D objects.
        if (rectangle == null) return null;
        var canvas = button.GetComponentInParent<Canvas>();
        var camera = canvas?.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas?.worldCamera;
        var center = RectTransformUtility.WorldToScreenPoint(camera, rectangle.TransformPoint(rectangle.rect.center));
        var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
        rectangle.GetWorldCorners(corners);
        var points = corners.Select(point => RectTransformUtility.WorldToScreenPoint(camera, point)).ToArray();
        var left = points.Min(p => p.x);
        var right = points.Max(p => p.x);
        var bottom = points.Min(p => p.y);
        var top = points.Max(p => p.y);
        var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = center }, hits);
        var target = hits.Count == 0 ? null : hits[0].gameObject;
        return new
        {
            x = center.x, y = Screen.height - center.y, width = points.Max(p => p.x) - points.Min(p => p.x),
            height = points.Max(p => p.y) - points.Min(p => p.y), enabled = button.IsInteractable(),
            visibleWidth = Math.Max(0, Math.Min(Screen.width, right) - Math.Max(0, left)),
            visibleHeight = Math.Max(0, Math.Min(Screen.height, top) - Math.Max(0, bottom)),
            inside = points.All(p => p.x >= 0 && p.x <= Screen.width && p.y >= 0 && p.y <= Screen.height),
            reachable = target != null && target.transform.IsChildOf(button.transform),
            topHit = target?.name
        };
    }
}
