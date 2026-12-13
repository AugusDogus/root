using dwd.core.data.composition;
using HarmonyLib;
using dwd.core.settings;
using dwd.core.settings.playerPrefs.definitions;
using tuber.canis;
using tuber.client.data;
using tuber.client.match.data;
using tuber.client.prompt;
using tuber.client.prompt.commands;
using tuber.client.menus.prompts;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RootEngineProbe;

// Adapt Root's setup model and prefab. Root still owns its option controls,
// faction picker, Clockwork configuration and conversion to match initialization.
internal sealed class NativeOnlineSetupFlow
{
    private static NativeOnlineSetupFlow? active;
    private static bool patched;
    private readonly Action<Networking.lobby.CreateLobbyGame> configured;
    private readonly Action cancelled;
    private DisplayTuberPrompt? command;
    private ConfigureGamePrompt? prompt;
    private TMPro.TMP_Text? title;
    private ConfigureOnlineGamePromptBehaviour? view;
    private CanvasGroup? loading;
    private NativeSeatCaption[] captions = Array.Empty<NativeSeatCaption>();
    public ConfigureGamePrompt? Current => view != null && prompt is { SceneLoaded: true, Resolved: false } ? prompt : null;

    public NativeOnlineSetupFlow(Action<Networking.lobby.CreateLobbyGame> configured, Action cancelled)
    { this.configured = configured; this.cancelled = cancelled; }

    public void Show()
    {
        PrivatePlaytestContent.Install();
        Install();
        for (var seat = 4; seat < 6; seat++)
        {
            var key = $"OnlineGamePlayer{seat}";
            if (PrefsManager.configDefinitionMap.ContainsKey(key + "Factions")) continue;
            PrefsManager.AddConfig(key + "Factions", IntPrefDefinition.SystemPref($"RootSixPlayer.OnlinePlayer{seat}.Faction", 4, null).Cast<ISettingDefinition>());
            PrefsManager.AddConfig(key + "Type", IntPrefDefinition.SystemPref($"RootSixPlayer.OnlinePlayer{seat}.Type", 0, null).Cast<ISettingDefinition>());
            PrefsManager.AddConfig(key + "ClockworkConfig", StringPrefDefinition.SystemPref($"RootSixPlayer.OnlinePlayer{seat}.Clockwork", "", null).Cast<ISettingDefinition>());
        }
        dwd.core.account.AccountProvider.Find().InitializeWithOfflineID(new Canis.utils.ids.AccountID(Guid.NewGuid().ToString()));
        prompt = new ConfigureGamePrompt();
        active = this;
        ExtendModel(prompt);
        command = new DisplayTuberPrompt(TuberModalScope.Menus,
            prompt.Cast<dwd.core.ui.prompt.prompts.IPrompt>(), new TuberPromptDisplayData(false, true));
        dwd.core.commands.CommandExecutor.Get().Execute(command);
    }

    public void Update()
    {
        foreach (var caption in captions) caption.Refresh();
        if (loading != null && prompt?.SceneLoaded == true)
        {
            loading.alpha = 1;
            loading.interactable = true;
            loading.blocksRaycasts = true;
            Object.Destroy(loading);
            loading = null;
        }
        if (view != null && title == null)
            title = view.GetComponentsInChildren<TMPro.TMP_Text>(true).FirstOrDefault(item => item.name == "HeaderText");
        if (title != null && title.text != "Six Player") title.text = "Six Player";
        if (command is not { Completed: true } completed) return;
        command = null;
        captions = Array.Empty<NativeSeatCaption>();
        loading = null;
        title = null;
        view = null;
        active = null;
        if (prompt?.Result is { } result)
        {
            result.Password = "";
            configured(result);
        }
        else cancelled();
    }

    private static bool Owns(ConfigureGamePrompt prompt) =>
        active?.prompt is { } current && prompt.Pointer == current.Pointer;

    private static void Install()
    {
        if (patched) return;
        var harmony = new Harmony("local.root.native-online-setup");
        harmony.Patch(AccessTools.Method(typeof(ConfigureOnlineGamePromptBehaviour), "initialize"),
            prefix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(ExtendView)),
            postfix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(RestoreAdditionalSeats)));
        harmony.Patch(AccessTools.Method(typeof(ConfigureOnlineGamePromptBehaviour), "OnDestroy"),
            prefix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(SaveAdditionalSeats)));
        harmony.Patch(AccessTools.Method(typeof(ConfigureOnlineGamePromptBehaviour), "Event_Back"),
            prefix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(Back)));
        harmony.Patch(AccessTools.Method(typeof(ConfigureOnlineGamePromptBehaviour), "Event_ResetToDefault"),
            postfix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(ResetAdditionalSeats)));
        harmony.Patch(AccessTools.Method(typeof(ConfigureGameScenePromptBehaviour), "initialize"),
            prefix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(ExtendScene)));
        harmony.Patch(AccessTools.Method(typeof(ConfigureGameDetailsPromptBehaviour), "initialize"),
            postfix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(ConfigureDetails)));
        harmony.Patch(AccessTools.Method(typeof(PlayerConfigurationPromptBehaviour), "initialize"),
            prefix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(ConfigurePicker)),
            postfix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(FitPicker)));
        harmony.Patch(AccessTools.Method(typeof(PlayerConfigurationPromptBehaviour), "UpdateActiveToggles"),
            prefix: new HarmonyMethod(typeof(NativeOnlineSetupFlow), nameof(AllowComputerFaction)));
        patched = true;
    }

    private static void ConfigurePicker(PlayerConfigurationPromptBehaviour __instance)
    {
        if (active?.view == null) return;
        var picker = __instance.Prompt;
        picker._MaxHumans_k__BackingField = 6;
        // Online setup normally reserves faction selection for the guest.
        // A CPU seat has no guest, so let its host use the native picker.
        AllowComputerFaction(__instance, picker.PromptData.GetOne<PlayerTypeData>().Type);
    }

    private static void AllowComputerFaction(PlayerConfigurationPromptBehaviour __instance, PlayerTypeData.PlayerType __0)
    {
        if (active?.view == null) return;
        var picker = __instance.Prompt;
        var locks = picker.PromptData.GetOne<PlayerSlotLockData>();
        var config = picker.MatchConfigData;
        if (locks.PlayerTypeLocked || config.RandomFactions || config.AdvancedSetup && !config.DisableFactionDraft) return;
        locks.FactionLocked = __0 == PlayerTypeData.PlayerType.Human;
    }

    private static void FitPicker(PlayerConfigurationPromptBehaviour __instance)
    {
        if (active?.view == null) return;
        // The stock three-column grid scrolls halfway through its last row.
        // Fit four complete rows and retain the native toggle navigation.
        var grid = __instance.GetComponentInChildren<GridLayoutGroup>();
        if (grid == null || grid.name != "Content") return;
        var rect = grid.GetComponent<RectTransform>();
        const float scale = .85f;
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 3;
        grid.childAlignment = TextAnchor.UpperCenter;
        grid.spacing = new Vector2(34, 12);
        // The ScrollRect has no width yet during initialize. Stretch the
        // unscaled grid relative to its viewport so it remains centered.
        rect.anchorMax = new Vector2(1 / scale, rect.anchorMax.y);
        rect.sizeDelta = new Vector2(0, rect.sizeDelta.y);
        rect.localScale = new Vector3(scale, scale, 1);
    }

    private static void RestoreAdditionalSeats(ConfigureOnlineGamePromptBehaviour __instance)
    {
        if (!Owns(__instance.Prompt)) return;
        // Root restores only the four slots declared by its original prompt.
        // Reuse its preference conversion for controller, faction and Clockwork.
        for (var seat = 4; seat < 6; seat++) __instance.SetupPlayerPrefForIndex(seat);
        if (active is { } flow)
            flow.captions = Enumerable.Range(1, 5).Select(index =>
                new NativeSeatCaption(__instance.playerSlots[index], __instance.Prompt.PlayerSlots[index])).ToArray();
    }

    private static void SaveAdditionalSeats(ConfigureOnlineGamePromptBehaviour __instance)
    {
        if (!Owns(__instance.Prompt)) return;
        for (var seat = 4; seat < 6; seat++) __instance.SavePlayerPreferences(seat);
    }

    private static bool Back(ConfigureOnlineGamePromptBehaviour __instance)
    {
        if (!Owns(__instance.Prompt)) return true;
        // The stock handler also starts RunOnlineMatchesFlow and official login.
        // Our completion handler already returns to the private menu.
        __instance.Prompt.Dismiss();
        return false;
    }

    private static void ResetAdditionalSeats(ConfigureOnlineGamePromptBehaviour __instance)
    {
        if (!Owns(__instance.Prompt)) return;
        // The native reset explicitly names only the original four slots.
        __instance.Prompt.PlayerSlots[1].GetOne<PlayerSlotLockData>().PlayerTypeLocked = false;
        for (var seat = 4; seat < 6; seat++)
        {
            var slot = __instance.Prompt.PlayerSlots[seat];
            slot.GetOne<PlayerTypeData>().Type = PlayerTypeData.PlayerType.Human;
            slot.GetOne<FactionData>().Faction = new Il2CppSystem.Nullable<tuber_canis.data.Factions>(tuber_canis.data.Factions.Invalid);
            slot.GetOne<PlayerSlotLockData>().FactionLocked = true;
            slot.GetOne<PlayerSlotLockData>().PlayerTypeLocked = false;
        }
    }

    private static void ConfigureDetails(ConfigureGameDetailsPromptBehaviour __instance)
    {
        if (active is not null) NativePrivateOptions.Configure(__instance);
    }

    private static void ExtendScene(ConfigureGameScenePromptBehaviour __instance)
    {
        if (__instance.Prompt.TryCast<ConfigureGamePrompt>() is not { } prompt || !Owns(prompt)) return;
        ExtendModel(prompt);
        NativeSetupScene.Extend(__instance);
    }

    private static void ExtendModel(ConfigureGamePrompt __instance)
    {
        if (!Owns(__instance)) return;
        __instance.PlayerSlots[1].GetOne<PlayerSlotLockData>().PlayerTypeLocked = false;
        var slots = __instance.PlayerSlots.list.Cast<Il2CppSystem.Collections.Generic.ICollection<DataComposition>>();
        while (slots.Count < 6)
        {
            var faction = new FactionData(new Il2CppSystem.Nullable<tuber_canis.data.Factions>(tuber_canis.data.Factions.Invalid));
            var controller = new PlayerTypeData(PlayerTypeData.PlayerType.Human);
            var locks = new PlayerSlotLockData(true, false);
            slots.Add(new DataComposition(new DataComponent[]
            {
                new PlayerJoinSlotNameData(locks, faction, controller, false),
                locks, faction, controller, new lib.src.data.ClockworkConfigData(),
                new AllowedRandomFactionsData { AllowedFactions = __instance.PlayerSlots[0].GetOne<AllowedRandomFactionsData>().AllowedFactions.ToArray() }
            }));
        }
    }

    private static void ExtendView(ConfigureOnlineGamePromptBehaviour __instance)
    {
        if (!Owns(__instance.Prompt) || __instance.playerSlots.Length == 6) return;
        if (active is { } flow)
        {
            flow.view = __instance;
            if (!__instance.Prompt.SceneLoaded)
            {
                var group = __instance.gameObject.AddComponent<CanvasGroup>();
                group.alpha = 0;
                group.interactable = false;
                group.blocksRaycasts = false;
                flow.loading = group;
            }
        }
        ExtendModel(__instance.Prompt);
        __instance.playerSlots = NativeSixSeatLayout.Extend(__instance.playerSlots.ToArray());
        foreach (var spacing in __instance.GetComponentsInChildren<tuber.client.menus.behaviours.PlayerSlotSpacingRenderer>(true))
            spacing.enabled = false;
    }
}
