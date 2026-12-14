using HarmonyLib;
using lotus;
using TMPro;
using tuber.client.chat;
using tuber.client.match;
using tuber.client.match.ui;
using UnityEngine;
using UnityEngine.UI;

namespace RootEngineProbe;

// Fit Root's existing scroll views into the space below its top row and above
// the hand. Use the native 1080-unit canvas so letterboxing and animated
// anchored positions still belong to Root.
internal sealed class NativeBoardPanels
{
    private TuberActionLog? log;
    private RectTransform? anchor;
    private ChatView? chat;
    private RectTransform? panel;
    private RectTransform? canvas;
    private TMP_Text? emptyChat;
    private bool fitNewest;
    private bool wasReading;
    private float nextSearch;

    public static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(TuberActionLogEntry), nameof(TuberActionLogEntry.Init)),
            postfix: new HarmonyMethod(typeof(NativeBoardPanels), nameof(ReadOnPaper)));
    }

    private static void ReadOnPaper(TuberActionLogEntry __instance)
    {
        if (PrivateClient.Active is null || __instance.body == null || !__instance.body.richText ||
            __instance.body.text is not { Length: > 0 } original) return;
        var readable = HistoryInk.Apply(original);
        if (readable != original) __instance.body.text = readable;
    }

    public void Update()
    {
        FollowChatAnimation();
        if (log == null)
        {
            if (Time.unscaledTime < nextSearch) return;
            nextSearch = Time.unscaledTime + 1;
            log = UnityEngine.Object.FindObjectOfType<TuberActionLog>();
            if (log == null) return;
            anchor = log.transform.Find("Log_Anchor")?.TryCast<RectTransform>();
            wasReading = false;
        }
        if (log.expanded && chat != null && !chat.panelCollapsed)
        {
            // Both native shortcuts occupy the same edge of the playmat.
            // The newly opened panel wins, including a reply from Table talk.
            if (wasReading) log.Event_ToggleExpanded();
            else chat.Event_Collapse();
        }
        if (!wasReading && log.expanded) fitNewest = true;
        wasReading = log.expanded;
        if (!wasReading || anchor == null || log.logContainer == null) return;
        // The native content fitter knows the actual localized line heights.
        // Keep the top fixed and only reserve space for rows that exist.
        var content = log.logContainer.rect.height;
        if (content <= 0) return;
        var height = Mathf.Clamp(content + 64, 170, 730);
        if (Mathf.Abs(anchor.sizeDelta.y - height) > .5f)
            anchor.sizeDelta = new Vector2(anchor.sizeDelta.x, height);
        // Populate and layout finish on different frames. Snap once after
        // sizing, then leave position to the reader and native auto-scroll.
        else if (fitNewest && log.initialized && log.instantiatedLogEntries?.Count > 0)
        {
            fitNewest = false;
            log.Event_ScrollToBottom();
        }
    }

    public void FitChat(ChatView view, bool empty)
    {
        if (view.chatProvider?.TryCast<TuberGameChatProvider>() == null || view.name != "InGameChatPanel" ||
            view.transform.Find("Panel")?.TryCast<RectTransform>() is not { } panel) return;
        chat = view;
        this.panel = panel;
        canvas = panel.parent?.TryCast<RectTransform>();
        panel.pivot = new Vector2(1, 1 - 145f / 576);
        FollowChatAnimation();
        if (panel.Find("P_ui_ScrollView/Viewport") is not { } viewport ||
            view.messageInput?.textComponent?.font is not { } font || PrivateClient.Active is not { } client) return;
        var rect = new GameObject("Empty table chat").AddComponent<RectTransform>();
        rect.SetParent(viewport, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(26, 24);
        rect.offsetMax = new Vector2(-26, -24);
        emptyChat = rect.gameObject.AddComponent<TextMeshProUGUI>();
        emptyChat.raycastTarget = false;
        emptyChat.font = font;
        emptyChat.color = NativeMenuView.Ink;
        emptyChat.alignment = TextAlignmentOptions.Center;
        emptyChat.fontSize = 26;
        var solo = !Enumerable.Range(1, 5).Any(client.Setup.IsHumanSeat);
        emptyChat.text = solo
            ? "<size=34>Table notes</size>\n\nPlaying against AI? Use this space to keep notes for your match."
            : "<size=34>Table talk</size>\n\nEveryone at the table can read your messages.\n\nOpen Match for quick replies.";
        ShowEmptyChat(empty);
    }

    public void ShowEmptyChat(bool empty)
    {
        if (emptyChat != null) emptyChat.gameObject.SetActive(empty);
    }

    private void FollowChatAnimation()
    {
        if (panel == null || canvas == null) return;
        var width = canvas.rect.width;
        if (width <= 0) return;
        // The animator owns sizeDelta (417 x 576) and position. Widen to
        // match the log, then move the extra width offscreen with the native
        // slide, so even an ultrawide board has no remnant at the right edge.
        var extra = 93f / width;
        var progress = Mathf.InverseLerp(-22f, 450f, panel.anchoredPosition.x);
        var right = 1 + extra * progress;
        var min = new Vector2(right - extra, .897f);
        var max = new Vector2(right, 1);
        if (panel.anchorMin != min) panel.anchorMin = min;
        if (panel.anchorMax != max) panel.anchorMax = max;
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
        if (message.nameField.rectTransform.parent?.TryCast<RectTransform>() is { } block &&
            block.name == "NameBlockLayout" && block.parent == header)
        {
            block.anchorMax = new Vector2(1, block.anchorMax.y);
            block.offsetMin = new Vector2(0, block.offsetMin.y);
            block.offsetMax = new Vector2(-message.timestamp.rectTransform.rect.width - 12, block.offsetMax.y);
        }
        message.nameField.fontSizeMin = 21;
        message.nameField.fontSizeMax = 27;
        message.nameField.enableWordWrapping = false;
        message.nameField.overflowMode = TMPro.TextOverflowModes.Ellipsis;
        message.nameField.parseCtrlCharacters = false;
    }
}
