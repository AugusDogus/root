using TMPro;
using tuber.client.data;
using tuber.client.match.data;
using tuber_canis.data;
using UnityEngine;
using UnityEngine.UI;

namespace RootEngineProbe;

// Root's online slot shows only "AI" even after selecting a faction. Keep
// that controller selector intact and label the choice on the same plaque.
internal sealed class NativeSeatCaption
{
    private readonly FactionData faction;
    private readonly PlayerTypeData controller;
    private readonly TMP_Text caption;
    private readonly GameObject strip;
    private ulong version = ulong.MaxValue;
    private PlayerTypeData.PlayerType lastType;

    public NativeSeatCaption(SubscriptionProvider view, dwd.core.data.composition.DataComposition slot)
    {
        faction = slot.GetOne<FactionData>();
        controller = slot.GetOne<PlayerTypeData>();
        strip = new GameObject("Computer faction");
        var background = strip.AddComponent<Image>();
        background.rectTransform.SetParent(view.transform, false);
        background.rectTransform.anchoredPosition = new Vector2(0, -75);
        background.rectTransform.sizeDelta = new Vector2(334, 73);
        background.sprite = view.transform.Find("P_ui_ParchmentBacker")?.GetComponent<Image>()?.sprite;
        background.type = Image.Type.Sliced;
        background.color = new Color(.18f, .14f, .10f, .96f);
        background.raycastTarget = false;
        caption = new GameObject("Chosen faction").AddComponent<TextMeshProUGUI>();
        caption.rectTransform.SetParent(strip.transform, false);
        caption.rectTransform.sizeDelta = new Vector2(307, 55);
        caption.font = view.GetComponentsInChildren<TMP_Text>(true).First(text => text.name == "Type Title").font;
        caption.color = NativeMenuView.Cream;
        caption.alignment = TextAlignmentOptions.Center;
        caption.enableAutoSizing = true;
        caption.fontSizeMin = 22;
        caption.fontSizeMax = 32;
        caption.lineSpacing = -4;
        caption.raycastTarget = false;
        Refresh();
    }

    public void Refresh()
    {
        if (strip == null) return;
        var current = faction.Version;
        var type = controller.Type;
        if (version == current && type == lastType) return;
        version = current;
        lastType = type;
        var computer = type is PlayerTypeData.PlayerType.CPU or PlayerTypeData.PlayerType.Clockwork;
        strip.SetActive(computer);
        if (!computer) return;
        caption.text = Read(faction) is { } selected && selected != Factions.Invalid
            ? MatchSetup.FactionName((int)selected) : "Random faction";
    }

    public static Factions? Read(FactionData data)
    {
        // The generated IL2CPP Nullable<Factions> getter loses the contained
        // value. Match the native representation, never the localized label.
        var text = data.ToString();
        const string prefix = "FactionData: ";
        return text.StartsWith(prefix, StringComparison.Ordinal) &&
            Enum.TryParse<Factions>(text.AsSpan(prefix.Length), out var value) && Enum.IsDefined(value)
                ? value : null;
    }
}
