using System.Runtime.InteropServices;
using UnityEngine;

namespace RootEngineProbe;

// When XWayland sends geometry and maximization together, Wine 11 can handle
// SC_MAXIMIZE and leave the actual client rectangle pending until focus changes.
internal sealed class ProtonWindow
{
    // WM_WINE_WINDOW_STATE_CHANGED in Wine's include/ntuser.h is private.
    // Only use it on the verified major version and X11 driver.
    private const uint WindowStateChanged = 0x8000000a;
    private IntPtr maximized;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr WineVersion();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetProp(IntPtr window, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    private ProtonWindow() { }

    public static ProtonWindow? Create()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var module = GetModuleHandle("ntdll.dll");
        if (module == IntPtr.Zero || !NativeLibrary.TryGetExport(module, "wine_get_version", out var address)) return null;
        var version = Marshal.GetDelegateForFunctionPointer<WineVersion>(address)();
        return Version.TryParse(Marshal.PtrToStringAnsi(version), out var wine) && wine.Major == 11 ? new() : null;
    }

    public void Update()
    {
        var window = GetActiveWindow();
        if (window == IntPtr.Zero) return;
        if (!IsZoomed(window) || Screen.fullScreen)
        {
            maximized = IntPtr.Zero;
            return;
        }
        if (window == maximized) return;
        maximized = window;
        GetWindowThreadProcessId(window, out var process);
        if (process != Environment.ProcessId || GetProp(window, "__wine_x11_whole_window") == IntPtr.Zero) return;

        // Ask Wine to reconcile once. It owns the dimensions and restore bounds.
        if (!PostMessage(window, WindowStateChanged, IntPtr.Zero, IntPtr.Zero))
            Debug.LogWarning("Could not refresh the maximized Root window. Switch away and back if the view is clipped.");
    }
}
