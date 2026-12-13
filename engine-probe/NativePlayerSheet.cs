using HarmonyLib;
using lib.src.match.prompt.behaviours;
using UnityEngine;
using UnityEngine.UI;

namespace RootEngineProbe;

internal static class NativePlayerSheet
{
    public static void Install(Harmony harmony)
    {
        var fit = new HarmonyMethod(typeof(NativePlayerSheet), nameof(Fit));
        harmony.Patch(AccessTools.Method(typeof(PlayerInformationPromptBehaviour), "initialize"), postfix: fit);
        harmony.Patch(AccessTools.Method(typeof(PlayerInformationPromptBehaviour), "updatePlayerInfoPrompt"), postfix: fit);
    }

    public static RectTransform? Leader(GameObject? sheet) =>
        sheet == null || sheet.name != "P_ui_PlayerInformationEyrie(Clone)" ? null :
        sheet.transform.Find("Root/ClassInfo/VerticalLayoutGroup/TopGroup/LeaderImage")?.TryCast<RectTransform>();

    private static void Fit(PlayerInformationPromptBehaviour __instance)
    {
        if (PrivateClient.Active is null || __instance.currentPlayerInfoPrefabs?.Count != 6) return;
        FitArrow(__instance.leftButton);
        FitArrow(__instance.rightButton);
        // Move only the instantiated portrait. The Builder's tail otherwise
        // covers the first words of Lords of the Forest.
        if (Leader(__instance.currentShownPlayerInfo) is { } portrait)
            portrait.anchoredPosition = new Vector2(-538, portrait.anchoredPosition.y);
    }

    private static void FitArrow(Button button)
    {
        if (button == null || button.transform.TryCast<RectTransform>() is not { } arrow ||
            arrow.parent?.TryCast<RectTransform>() is not { } holder) return;
        // The left holder is mirrored. Both arrows have 90 canvas units
        // before the Alliance's Martial Law text on a 16:10 board.
        arrow.sizeDelta = new Vector2(80, 80);
        arrow.anchoredPosition = new Vector2(holder.rect.width / 2 - 48, 0);
    }
}
