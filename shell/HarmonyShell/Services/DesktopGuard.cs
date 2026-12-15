using HarmonyShell.Native;

namespace HarmonyShell.Services;

/// <summary>
/// Safely hides Windows's built-in desktop icon list (SysListView32 inside SHELLDLL_DefView)
/// while keeping the wallpaper intact, and guarantees restoration on exit or crash.
/// </summary>
internal sealed class DesktopGuard : IDisposable
{
    private bool _disposed;

    public bool IsNativeDesktopHidden { get; private set; }

    public void HideNativeDesktopIcons()
    {
        IsNativeDesktopHidden = true;
        SetDesktopListViewVisible(show: false);
    }

    public void RestoreNativeDesktopIcons()
    {
        IsNativeDesktopHidden = false;
        SetDesktopListViewVisible(show: true);
    }

    public bool ToggleNativeDesktopIcons()
    {
        if (IsNativeDesktopHidden) RestoreNativeDesktopIcons();
        else HideNativeDesktopIcons();
        return IsNativeDesktopHidden;
    }

    public static void ForceRestoreImmediate()
    {
        SetDesktopListViewVisible(show: true);
    }

    public static IntPtr FindProgmanWindow()
    {
        return Win32Native.FindWindow("Progman", null);
    }

    private static IntPtr FindDesktopListView()
    {
        IntPtr listView = IntPtr.Zero;

        IntPtr progman = Win32Native.FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            IntPtr defView = Win32Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                listView = Win32Native.FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
                if (listView != IntPtr.Zero) return listView;
            }
        }

        // On some Windows 10/11 configurations SHELLDLL_DefView lives inside a WorkerW window
        Win32Native.EnumWindows((hwnd, _) =>
        {
            IntPtr defView = Win32Native.FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                IntPtr lv = Win32Native.FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
                if (lv != IntPtr.Zero)
                {
                    listView = lv;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);

        return listView;
    }

    private static void SetDesktopListViewVisible(bool show)
    {
        IntPtr lv = FindDesktopListView();
        if (lv == IntPtr.Zero) return;
        if (Win32Native.IsWindowVisible(lv) != show)
        {
            Win32Native.ShowWindow(lv, show ? Win32Native.SW_SHOW : Win32Native.SW_HIDE);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RestoreNativeDesktopIcons();
    }
}
