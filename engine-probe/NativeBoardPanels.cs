using lotus;
using tuber.client.chat;
using tuber.client.match;
using UnityEngine;
using UnityEngine.UI;

namespace RootEngineProbe;

// Fit Root's existing scroll views into the space below its top row and above
// the hand. Use the native 1080-unit canvas so letterboxing and animated
// anchored positions still belong to Root.
internal static class NativeBoardPanels
{
    public static void FitChat(ChatView view)
    {
        if (view.chatProvider?.TryCast<TuberGameChatProvider>() == null || view.name != "InGameChatPanel" ||
            view.transform.Find("Panel")?.TryCast<RectTransform>() is not { } panel) return;
        // The animator owns sizeDelta (417 x 576) and its position. Stretch
        // the viewport on wider boards and lift the top edge from 275 to 130.
        panel.anchorMin = new Vector2(.946f, .897f);
        panel.pivot = new Vector2(1, 1 - 145f / 576);
    }

    public static void FitMessage(TuberChatMessageView message)
    {
        if (message.GetComponent<VerticalLayoutGroup>() is not { } column ||
            message.messageField == null || message.nameField == null || message.timestamp == null) return;
        // MessageContent used to reserve the full timestamp width even on
        // lines below it. Let the native vertical fitter measure wrapped text.
        column.padding = new RectOffset(24, 24, 57, 17);
        column.childControlWidth = true;
        column.childForceExpandWidth = true;
        message.messageField.enableWordWrapping = true;
        var header = message.timestamp.rectTransform.parent?.TryCast<RectTransform>();
        if (header == null || header.name != "NameHeader") return;
        header.offsetMin = new Vector2(18, header.offsetMin.y);
        header.offsetMax = new Vector2(-18, header.offsetMax.y);
        message.timestamp.rectTransform.anchoredPosition = Vector2.zero;
        message.nameField.fontSizeMin = 21;
        message.nameField.fontSizeMax = 27;
        message.nameField.enableWordWrapping = false;
        message.nameField.overflowMode = TMPro.TextOverflowModes.Ellipsis;
        message.nameField.parseCtrlCharacters = false;
    }
}
