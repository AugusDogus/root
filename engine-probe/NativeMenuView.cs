using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RootEngineProbe;

// The landing scene already loads Root's menu atlas and typefaces. Use live
// references and fall back to the landing button if a themed sprite is absent.
internal sealed class NativeMenuView
{
    public enum Style { Primary, Secondary, Row, Quiet, Toolbar, Danger }
    public static readonly Color Ink = new(.16f, .11f, .08f);
    public static readonly Color Cream = new(1, .97f, .87f);
    private readonly Action<string> onError;
    private readonly Dictionary<string, Sprite> sprites = new();
    private Sprite? buttonPaper;
    private TMP_FontAsset? title;
    private TMP_FontAsset? body;
    private TMP_FontAsset? bold;
    private RectTransform? content;
    public GameObject? Root { get; private set; }
    public GameObject? Page { get; private set; }

    public NativeMenuView(Action<string> onError) => this.onError = onError;

    public void Mount(Sprite paper, TMP_FontAsset header)
    {
        buttonPaper = paper;
        title = header;
        var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        body = fonts.FirstOrDefault(font => font.name == "F_bdy_BaskervilleTenPro") ?? header;
        bold = fonts.FirstOrDefault(font => font.name == "F_bdy_BaskervilleTenProBold") ?? body;
        foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
            if (sprite.name.StartsWith("S_", StringComparison.Ordinal)) sprites.TryAdd(sprite.name, sprite);
        Root = new GameObject("Root Six Player Menu");
        Object.DontDestroyOnLoad(Root);
        var canvas = Root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = Root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 800);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        Root.AddComponent<GraphicRaycaster>();
    }

    public void Destroy()
    {
        sprites.Clear();
        if (Root != null) Object.Destroy(Root);
        Root = null; Page = null; content = null;
    }

    public void Begin(bool dialog)
    {
        if (Page != null) { Page.SetActive(false); Object.Destroy(Page); }
        if (Root == null) return;
        // Root renders its settings shortcut on a separate, high-priority
        // canvas. A modal backdrop must cover it and block clicks through it.
        Root.GetComponent<Canvas>().sortingOrder = dialog ? 32000 : 100;
        Page = new GameObject("Six Player Controls");
        var rect = Page.AddComponent<RectTransform>();
        rect.SetParent(Root.transform, false);
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
        // Root letterboxes displays narrower than 16:10. Its black bars also
        // block pointer input, so center the controls in the playable area.
        content = new GameObject("Game area").AddComponent<RectTransform>();
        content.SetParent(rect, false);
        content.anchorMin = new Vector2(dialog ? .5f : 0, .5f);
        content.anchorMax = new Vector2(dialog ? .5f : 1, .5f);
        content.sizeDelta = new Vector2(dialog ? 1280 : 0, 800);
        content.anchoredPosition = Vector2.zero;
        if (dialog) Page.AddComponent<Image>().color = new Color(.05f, .04f, .025f, .68f);
    }

    public void Panel(string heading, float width, float top, float bottom, string? icon = null)
    {
        var left = (1280 - width) / 2;
        Art("S_frm_PaperEdgeFilled", left + 6, top + 12, width, bottom - top, new Color(.08f, .04f, .02f, .48f));
        Art("S_frm_PaperEdgeFilled", left, top, width, bottom - top, new Color(1, .95f, .82f));
        Art("S_frm_PaperEdge", left, top, width, bottom - top);
        Art("S_frm_Dialog_Header", left + 7, top + 6, width - 14, 85, new Color(.36f, .22f, .16f));
        if (icon is not null) Icon(icon, left + 29, top + 15, 64);
        Text(heading, left + 98, top + 10, width - 196, 74, 37, face: Face.Title, color: Cream);
    }

    private GameObject Element(string name, float x, float y, float width, float height, bool right)
    {
        if (content == null) throw new InvalidOperationException("Menu controls are not ready.");
        var item = new GameObject(name);
        var rect = item.AddComponent<RectTransform>();
        rect.SetParent(content, false);
        rect.anchorMin = rect.anchorMax = right ? Vector2.one : Vector2.up;
        rect.pivot = Vector2.up;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        return item;
    }

    public Image Art(string name, float x, float y, float width, float height, Color? tint = null, bool right = false)
    {
        var image = Element(name, x, y, width, height, right).AddComponent<Image>();
        if (sprites.TryGetValue(name, out var sprite) && sprite != null)
        {
            image.sprite = sprite;
            image.type = sprite.border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;
        }
        else if (!tint.HasValue) image.enabled = false;
        image.color = tint ?? Color.white;
        image.raycastTarget = false;
        return image;
    }

    public void Icon(string name, float x, float y, float size, bool right = false)
    {
        if (!sprites.TryGetValue(name, out var sprite) || sprite == null) return;
        var image = Element(name, x, y, size, size, right).AddComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
    }

    public void Faction(int id, float x, float y, float size)
    {
        var kind = id switch
        {
            0 => "Marq", 1 => "Eyrie", 2 => "Alli", 3 or 5 => "Vaga", 6 => "Liz",
            7 => "Riv", 8 => "Duchy", 9 => "Corvid", 10 => "MechMarq", 11 => "ElectricEyrie",
            12 => "AutoAlli", 13 => "VagaBot", 14 => "Hundreds", 15 => "Keepers", _ => null
        };
        Icon(kind is null ? "S_icon_PlayerIcon" : $"S_icon_{kind}_Head", x, y, size);
    }

    public enum Face { Body, Bold, Title }
    public static void FitName(TMP_Text label, string name)
    {
        // Leave a deliberate ellipsis at a grapheme boundary. The full name
        // is available on the addressed player's table talk screen.
        label.enableWordWrapping = false;
        label.enableAutoSizing = false;
        var width = label.rectTransform.rect.width - 3;
        if (label.GetPreferredValues(name).x <= width) return;
        var offsets = System.Globalization.StringInfo.ParseCombiningCharacters(name);
        var low = 0;
        var high = offsets.Length - 1;
        while (low < high)
        {
            var index = (low + high + 1) / 2;
            if (label.GetPreferredValues(name[..offsets[index]] + "…").x <= width) low = index;
            else high = index - 1;
        }
        label.text = name[..offsets[low]] + "…";
    }

    public TMP_Text Text(string value, float x, float y, float width, float height, float size,
        TextAlignmentOptions alignment = TextAlignmentOptions.Center, Face face = Face.Body, Color? color = null, bool right = false)
    {
        var label = Element("Label", x, y, width, height, right).AddComponent<TextMeshProUGUI>();
        label.font = face switch { Face.Title => title, Face.Bold => bold, _ => body };
        label.richText = false;
        label.parseCtrlCharacters = false;
        label.fontSize = size;
        label.enableAutoSizing = true;
        label.fontSizeMin = Math.Min(18, size);
        label.fontSizeMax = size;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.color = color ?? Ink;
        label.alignment = alignment;
        label.raycastTarget = false;
        label.text = value;
        return label;
    }

    public void Button(string title, float x, float y, float width, float height, Action action,
        Style style = Style.Secondary, bool right = false, string? icon = null, string? id = null)
    {
        ActionArea(id ?? title, x, y, width, height, action, style, right);
        if (icon is not null) Icon(icon, x + 15, y + 12, height - 20, right);
        var inset = icon is null ? 16 : height + 8;
        Text(title, x + inset, y + 2, width - inset - 16, height, Math.Min(31, height / 2),
            face: style == Style.Row ? Face.Bold : Face.Title, color: style == Style.Row ? Ink : Cream, right: right);
    }

    public void ActionArea(string id, float x, float y, float width, float height, Action action,
        Style style = Style.Row, bool right = false)
    {
        var item = Element(id, x, y, width, height, right);
        var image = item.AddComponent<Image>();
        var sprite = style switch
        {
            Style.Toolbar => "S_btn_SquareBacker",
            Style.Row => "S_btn_9sliceBackerOffWhite",
            _ => "S_btn_9sliceBacker"
        };
        image.sprite = sprites.GetValueOrDefault(sprite) ?? buttonPaper;
        image.type = style == Style.Toolbar ? Image.Type.Simple : Image.Type.Sliced;
        var button = item.AddComponent<Button>();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = style switch
        {
            Style.Primary => new Color(.92f, .46f, .22f),
            Style.Danger => new Color(.67f, .26f, .18f),
            Style.Secondary => new Color(.45f, .42f, .52f),
            Style.Quiet => new Color(.51f, .38f, .27f),
            Style.Toolbar => Color.white,
            _ => new Color(1, .94f, .79f)
        };
        colors.highlightedColor = style is Style.Row or Style.Toolbar ? new Color(1, .78f, .46f) : colors.normalColor * 1.18f;
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = colors.normalColor * .78f;
        colors.fadeDuration = .07f;
        button.colors = colors;
        button.onClick.AddListener((UnityEngine.Events.UnityAction)(() =>
        {
            if (!item.activeInHierarchy) return;
            try { action(); }
            catch (Exception error) { onError(error.Message); }
        }));
    }
}
