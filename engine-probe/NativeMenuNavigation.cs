using InControl;
using HarmonyLib;
using dwd.core.input.compositeModule;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Input = UnityEngine.Input;
using Object = UnityEngine.Object;

namespace RootEngineProbe;

// Leave Root's setup, lobby and board navigation to its input module.
// View (F6) opens the single private toolbar action on those screens.
internal sealed class NativeMenuNavigation
{
    private static bool installed;
    private static bool modal;
    private static int consumedFrame = -1;
    private static bool closingWithEscape;
    private readonly List<MenuButton> targets = new();
    private readonly List<Button> buttons = new();
    private readonly Dictionary<string, string> remembered = new();
    private RectTransform? ring;
    private bool navigating;
    private Vector3 mouse;
    private string? screen;
    public bool Focused => navigating && ring != null;

    // Root can process the same Back/Submit edge before or after our Update.
    // Suppress only game navigation and shortcuts under a private dialog.
    // Its pointer dispatcher must keep working for mouse takeover.
    public static void SetModal(bool active)
    {
        if (!installed)
        {
            var harmony = new Harmony("local.root.private-menu-input");
            foreach (var method in new[] { "processNavigation", "executeInputActions" })
                harmony.Patch(AccessTools.Method(typeof(CompositeInputModule), method),
                    prefix: new HarmonyMethod(typeof(NativeMenuNavigation), nameof(AllowGameInput)));
            harmony.Patch(AccessTools.Method(typeof(tuber.client.match.ui.SettingsButton), "Event_Show"),
                prefix: new HarmonyMethod(typeof(NativeMenuNavigation), nameof(AllowGameInput)));
            installed = true;
        }
        modal = active;
    }

    private static bool AllowGameInput() => !modal && !closingWithEscape && Time.frameCount != consumedFrame;

    private static MenuInput? Read(bool toolbar, InputDevice? testPad)
    {
        if (Input.GetKeyDown(KeyCode.F6)) return MenuInput.Toolbar;
        if (!toolbar)
        {
            if (Input.GetKeyDown(KeyCode.Escape)) return MenuInput.Back;
            if (Input.GetKeyDown(KeyCode.Return)) return MenuInput.Accept;
            if (Input.GetKeyDown(KeyCode.UpArrow)) return MenuInput.Up;
            if (Input.GetKeyDown(KeyCode.DownArrow)) return MenuInput.Down;
            if (Input.GetKeyDown(KeyCode.LeftArrow)) return MenuInput.Left;
            if (Input.GetKeyDown(KeyCode.RightArrow)) return MenuInput.Right;
        }
        var device = testPad;
        if (device is null)
        {
            if (!InputManager.IsSetup || !InputManager.Enabled) return null;
            device = InputManager.ActiveDevice;
            if (device is null || !device.IsAttached) return null;
        }
        if (device.LeftCommand.WasPressed || device.GetControl(InputControlType.View).WasPressed) return MenuInput.Toolbar;
        if (toolbar) return null;
        if (device.GetControl(InputControlType.Action2).WasPressed) return MenuInput.Back;
        if (device.GetControl(InputControlType.Action1).WasPressed) return MenuInput.Accept;
        if (device.DPadUp.WasPressed || device.LeftStickUp.WasPressed) return MenuInput.Up;
        if (device.DPadDown.WasPressed || device.LeftStickDown.WasPressed) return MenuInput.Down;
        if (device.DPadLeft.WasPressed || device.LeftStickLeft.WasPressed) return MenuInput.Left;
        if (device.DPadRight.WasPressed || device.LeftStickRight.WasPressed) return MenuInput.Right;
        return null;
    }

    public void Reset()
    {
        if (ring != null) Object.Destroy(ring.gameObject);
        ring = null;
        navigating = false;
        remembered.Clear();
        buttons.Clear();
        targets.Clear();
    }

    public void Update(string pageName, GameObject page, InputDevice? testPad)
    {
        // The board settings shortcut can run on release, after the private
        // dialog has already closed on key-down. Consume both edges.
        if (closingWithEscape && !Input.GetKey(KeyCode.Escape))
        {
            closingWithEscape = false;
            consumedFrame = Time.frameCount;
        }
        var toolbar = pageName is "playing" or "setup" or "lobby";
        if (navigating && (Input.GetMouseButtonDown(0) || (Input.mousePosition - mouse).sqrMagnitude > 16))
            Reset();
        var input = Read(toolbar, testPad);
        if (toolbar && input != MenuInput.Toolbar) return;
        if (input is null && (!navigating || ring != null)) return;
        if (!page.activeInHierarchy || EventSystem.current == null) return;
        Collect(page);
        if (targets.Count == 0) return;
        if (input is not null) consumedFrame = Time.frameCount;
        var fresh = !navigating || ring == null || screen != pageName;
        navigating = true;
        mouse = Input.mousePosition;
        screen = pageName;
        // Each new confirmation starts on Cancel, even if the last one
        // was dismissed with Back while Confirm was highlighted.
        var previous = fresh && pageName is ("confirm" or "confirm-invite")
            ? null : remembered.GetValueOrDefault(pageName);
        var selected = MenuNavigation.Initial(targets, previous);
        if (input == MenuInput.Back)
        {
            var cancel = targets.FindIndex(target => MenuNavigation.IsBack(target.Name));
            if (cancel >= 0)
            {
                closingWithEscape = Input.GetKeyDown(KeyCode.Escape);
                buttons[cancel].onClick.Invoke();
            }
            return;
        }
        if (toolbar || input == MenuInput.Accept && !fresh && ring != null && ring.parent == buttons[selected].transform)
        {
            buttons[selected].onClick.Invoke();
            return;
        }
        if (!fresh && input is { } direction) selected = MenuNavigation.Move(targets, selected, direction);
        remembered[pageName] = targets[selected].Name;
        ShowFocus(buttons[selected]);
    }

    private void Collect(GameObject page)
    {
        buttons.Clear();
        targets.Clear();
        var events = EventSystem.current;
        var pointer = new PointerEventData(events);
        var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
        foreach (var button in page.GetComponentsInChildren<Button>())
        {
            if (!button.isActiveAndEnabled || !button.IsInteractable()) continue;
            var rect = button.GetComponent<RectTransform>();
            var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            if (point.x < 0 || point.x >= Screen.width || point.y < 0 || point.y >= Screen.height) continue;
            pointer.position = point;
            events.RaycastAll(pointer, hits);
            if (hits.Count == 0 || !hits[0].gameObject.transform.IsChildOf(button.transform)) continue;
            buttons.Add(button);
            targets.Add(new(button.name, point.x, point.y, rect.rect.height * rect.lossyScale.y));
        }
    }

    private void ShowFocus(Button button)
    {
        if (ring == null)
        {
            ring = new GameObject("Six Player Focus").AddComponent<RectTransform>();
            ring.anchorMin = Vector2.zero;
            ring.anchorMax = Vector2.one;
            // Keep the outline in the gap between adjacent roster rows.
            ring.offsetMin = Vector2.zero;
            ring.offsetMax = Vector2.zero;
            Edge(ring, Vector2.zero, Vector2.up, new Vector2(4, 0));
            Edge(ring, Vector2.right, Vector2.one, new Vector2(4, 0));
            Edge(ring, Vector2.zero, Vector2.right, new Vector2(0, 4));
            Edge(ring, Vector2.up, Vector2.one, new Vector2(0, 4));
        }
        ring.SetParent(button.transform, false);
    }

    private static void Edge(RectTransform parent, Vector2 start, Vector2 end, Vector2 thickness)
    {
        var line = new GameObject("Focus edge").AddComponent<RectTransform>();
        line.SetParent(parent, false);
        line.anchorMin = start;
        line.anchorMax = end;
        line.sizeDelta = thickness;
        line.anchoredPosition = Vector2.zero;
        var image = line.gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.color = new Color(1, .76f, .19f);
        var outline = line.gameObject.AddComponent<Outline>();
        outline.effectDistance = new Vector2(1.5f, 1.5f);
        outline.effectColor = NativeMenuView.Ink;
    }
}
