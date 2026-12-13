using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RootEngineProbe;

internal static class NativeSixSeatLayout
{
    public static SubscriptionProvider[] Extend(SubscriptionProvider[] original)
    {
        if (original.Length == 6) return original;
        var slots = original.ToList();
        var template = slots[^1];
        var row = template.transform.parent;
        if (row.GetComponent<HorizontalLayoutGroup>() is { } layout) layout.enabled = false;
        while (slots.Count < 6)
            slots.Add(Object.Instantiate(template.gameObject, row).GetComponent<SubscriptionProvider>());
        for (var index = 0; index < 6; index++)
        {
            var holder = new GameObject($"Six-player slot {index + 1}").AddComponent<RectTransform>();
            holder.SetParent(row, false);
            // Six 342-unit native plaques share a 1964-unit rail. Extending
            // their centers into the margins leaves a gap between neighbors.
            holder.anchorMin = holder.anchorMax = new Vector2(.5f + (index - 2.5f) * .19f, .5f);
            holder.sizeDelta = new Vector2(290, 80);
            holder.anchoredPosition = Vector2.zero;
            holder.localScale = new Vector3(.735f, .735f, 1);
            var slot = slots[index].GetComponent<RectTransform>();
            slot.SetParent(holder, false);
            slot.anchorMin = slot.anchorMax = new Vector2(0.5f, 0.5f);
            slot.anchoredPosition = Vector2.zero;
            foreach (var button in slot.GetComponentsInChildren<Button>(true))
            {
                if (button.name is not ("Type Back" or "Type Forward" or "Back" or "Forward")) continue;
                var arrow = button.GetComponent<RectTransform>();
                arrow.sizeDelta = new Vector2(54, 54);
                arrow.anchoredPosition += Vector2.right * (arrow.anchoredPosition.x > 0 ? 4 : -4);
            }
            foreach (var label in slot.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label.name == "PlayerName")
                {
                    label.richText = false;
                    label.parseCtrlCharacters = false;
                    label.enableAutoSizing = true;
                    label.fontSizeMin = 23;
                    label.overflowMode = TextOverflowModes.Ellipsis;
                }
                if (label.name != "FactionTitle") continue;
                label.enableWordWrapping = true;
                label.enableAutoSizing = true;
                label.fontSizeMin = 24;
                label.fontSizeMax = 31;
                label.lineSpacing = -4;
                label.rectTransform.sizeDelta = new Vector2(215, 68);
            }
        }
        return slots.ToArray();
    }
}
