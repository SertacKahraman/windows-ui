using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using HarmonyShell.Native;

namespace HarmonyShell.Services;

internal enum AppBarDockEdge
{
    Top,
    Bottom,
}

/// <summary>
/// Anchors either the Top macOS menu bar (30 DIP real SHAppBarMessage ABE_TOP reservation)
/// or the Bottom HarmonyOS dock (56 DIP flush to bottom reusing Windows's bottom slot cleanly).
/// </summary>
internal sealed class AppBarManager : IDisposable
{
    public const uint TopAppBarCallbackMessage = Win32Native.WM_USER + 0x102;
    public const uint BottomAppBarCallbackMessage = Win32Native.WM_USER + 0x101;
    public const double TopBarDipHeight = 26.0;
    public const double BottomBarDipHeight = 56.0;

    private readonly double _dipHeight;
    private readonly uint _callbackMessage;
    private AppBarDockEdge _edge;
    private double? _customDipWidth;
    private IntPtr _hwnd;
    private Window? _window;
    private bool _appBarRegistered;
    private bool _isAutoHidden;
    private bool _hasAppliedRect;
    private Win32Native.RECT _lastAppliedRect;

    public AppBarDockEdge CurrentEdge => _edge;
    public uint CallbackMessage => _callbackMessage;
    public Win32Native.RECT CurrentPhysicalBounds { get; private set; }
    public event Action? Positioned;

    public AppBarManager(AppBarDockEdge edge, double? customDipHeight = null)
    {
        _edge = edge;
        _callbackMessage = edge == AppBarDockEdge.Top ? TopAppBarCallbackMessage : BottomAppBarCallbackMessage;
        _dipHeight = customDipHeight ?? (edge == AppBarDockEdge.Top ? TopBarDipHeight : BottomBarDipHeight);
    }

    public void SetCustomWidth(double? dipWidth)
    {
        if (_customDipWidth.HasValue && dipWidth.HasValue && Math.Abs(_customDipWidth.Value - dipWidth.Value) < 1.0)
        {
            return;
        }
        if (!_customDipWidth.HasValue && !dipWidth.HasValue) return;

        _customDipWidth = dipWidth;
        _hasAppliedRect = false;
        UpdatePosition();
    }

    public void SetEdge(AppBarDockEdge newEdge, bool reserveWorkArea)
    {
        if (_hwnd == IntPtr.Zero)
        {
            _edge = newEdge;
            return;
        }

        if (_edge == newEdge && _appBarRegistered == reserveWorkArea)
        {
            UpdatePosition();
            return;
        }

        if (_appBarRegistered)
        {
            Unregister();
        }

        _edge = newEdge;
        _hasAppliedRect = false;

        if (reserveWorkArea)
        {
            SetWorkAreaReservation(true);
        }
        else
        {
            UpdatePosition();
        }
    }

    public void Register(Window window, bool reserveWorkArea = false)
    {
        _window = window;
        _hwnd = new WindowInteropHelper(window).Handle;
        if (_hwnd == IntPtr.Zero) return;

        SetWorkAreaReservation(reserveWorkArea);
        UpdatePosition();
    }

    public void SetWorkAreaReservation(bool reserve)
    {
        if (_hwnd == IntPtr.Zero) return;

        if (reserve && !_appBarRegistered)
        {
            var data = new Win32Native.APPBARDATA
            {
                cbSize = Marshal.SizeOf<Win32Native.APPBARDATA>(),
                hWnd = _hwnd,
                uCallbackMessage = CallbackMessage,
            };
            Win32Native.SHAppBarMessage(Win32Native.ABM_NEW, ref data);
            _appBarRegistered = true;
            ShellLogger.Info($"Registered official SHAppBarMessage ({_edge}).");
            UpdatePosition();
        }
        else if (!reserve && _appBarRegistered)
        {
            Unregister();
            ShellLogger.Info($"Unregistered SHAppBarMessage ({_edge}).");
            UpdatePosition();
        }
    }

    public void UpdatePosition(bool force = false)
    {
        if (_hwnd == IntPtr.Zero || _window == null || _isAutoHidden) return;
        if (force) _hasAppliedRect = false;

        var mon = MonitorService.GetTargetMonitor();
        var bounds = mon.Bounds;
        double scaleX = mon.DpiScaleX;
        double scaleY = mon.DpiScaleY;
        int physicalHeight = Math.Max(26, (int)Math.Round(_dipHeight * scaleY));

        int physLeft = bounds.Left;
        int physRight = bounds.Right;
        if (!_appBarRegistered && _customDipWidth.HasValue)
        {
            int maxWidth = Math.Max(220, bounds.Width - (int)Math.Round(280 * scaleX));
            int physW = Math.Clamp((int)Math.Round(_customDipWidth.Value * scaleX), 160, maxWidth);
            physLeft = bounds.Left + (bounds.Width - physW) / 2;
            physRight = physLeft + physW;
        }

        var rect = _edge == AppBarDockEdge.Top
            ? new Win32Native.RECT
            {
                Left = physLeft,
                Right = physRight,
                Top = bounds.Top,
                Bottom = bounds.Top + physicalHeight,
            }
            : new Win32Native.RECT
            {
                Left = physLeft,
                Right = physRight,
                Bottom = bounds.Bottom,
                Top = bounds.Bottom - physicalHeight,
            };

        if (_appBarRegistered)
        {
            if (_hasAppliedRect
                && _lastAppliedRect.Left == rect.Left
                && _lastAppliedRect.Top == rect.Top
                && _lastAppliedRect.Right == rect.Right
                && _lastAppliedRect.Bottom == rect.Bottom
                && Win32Native.GetWindowRect(_hwnd, out var curRc)
                && curRc.Left == rect.Left
                && curRc.Top == rect.Top
                && curRc.Right == rect.Right
                && curRc.Bottom == rect.Bottom)
            {
                return;
            }

            var data = new Win32Native.APPBARDATA
            {
                cbSize = Marshal.SizeOf<Win32Native.APPBARDATA>(),
                hWnd = _hwnd,
                uEdge = _edge == AppBarDockEdge.Top ? Win32Native.ABE_TOP : Win32Native.ABE_BOTTOM,
                rc = rect,
            };
            Win32Native.SHAppBarMessage(Win32Native.ABM_QUERYPOS, ref data);
            if (_edge == AppBarDockEdge.Top)
            {
                data.rc.Bottom = data.rc.Top + physicalHeight;
            }
            else
            {
                data.rc.Top = data.rc.Bottom - physicalHeight;
            }
            Win32Native.SHAppBarMessage(Win32Native.ABM_SETPOS, ref data);
            rect = data.rc;
        }
        else if (_hasAppliedRect
            && _lastAppliedRect.Left == rect.Left
            && _lastAppliedRect.Top == rect.Top
            && _lastAppliedRect.Right == rect.Right
            && _lastAppliedRect.Bottom == rect.Bottom
            && Win32Native.GetWindowRect(_hwnd, out var curRc)
            && curRc.Left == rect.Left
            && curRc.Top == rect.Top
            && curRc.Right == rect.Right
            && curRc.Bottom == rect.Bottom)
        {
            return;
        }

        _hasAppliedRect = true;
        _lastAppliedRect = rect;
        CurrentPhysicalBounds = rect;

        // Move physical HWND first so cross-monitor DPI changes update WPF DpiScale cleanly
        Win32Native.SetWindowPos(
            _hwnd,
            Win32Native.HWND_TOPMOST,
            rect.Left,
            rect.Top,
            rect.Right - rect.Left,
            rect.Bottom - rect.Top,
            Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW);

        _window.Left = rect.Left / scaleX;
        _window.Top = rect.Top / scaleY;
        _window.Width = (rect.Right - rect.Left) / scaleX;
        _window.Height = (rect.Bottom - rect.Top) / scaleY;

        Win32Native.SetWindowPos(
            _hwnd,
            Win32Native.HWND_TOPMOST,
            rect.Left,
            rect.Top,
            rect.Right - rect.Left,
            rect.Bottom - rect.Top,
            Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW);

        ShellLogger.Info(
            $"AppBar({_edge}) positioned: phys=({rect.Left},{rect.Top},{rect.Right},{rect.Bottom}) " +
            $"dip=({_window.Left:F1},{_window.Top:F1},{_window.Width:F1}x{_window.Height:F1})");

        Positioned?.Invoke();
    }

    public void SetVisibility(bool visible)
    {
        if (_hwnd == IntPtr.Zero || _isAutoHidden) return;
        if (visible)
        {
            if (!Win32Native.IsWindowVisible(_hwnd))
            {
                Win32Native.ShowWindow(_hwnd, Win32Native.SW_SHOWNOACTIVATE);
                UpdatePosition();
            }
            else
            {
                // Keep strictly topmost above newly focused apps
                var r = CurrentPhysicalBounds;
                if (r.Right > r.Left && r.Bottom > r.Top)
                {
                    Win32Native.SetWindowPos(
                        _hwnd,
                        Win32Native.HWND_TOPMOST,
                        r.Left,
                        r.Top,
                        r.Right - r.Left,
                        r.Bottom - r.Top,
                        Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW);
                }
            }
        }
        else if (Win32Native.IsWindowVisible(_hwnd))
        {
            Win32Native.ShowWindow(_hwnd, Win32Native.SW_HIDE);
        }
    }

    public void SetFullscreenAutoHide(bool hide, bool restoreVisible = true)
    {
        if (_isAutoHidden == hide || _hwnd == IntPtr.Zero) return;
        _isAutoHidden = hide;

        if (hide)
        {
            Win32Native.ShowWindow(_hwnd, Win32Native.SW_HIDE);
        }
        else if (restoreVisible)
        {
            Win32Native.ShowWindow(_hwnd, Win32Native.SW_SHOWNOACTIVATE);
            UpdatePosition();
        }
    }

    public void Unregister()
    {
        if (!_appBarRegistered || _hwnd == IntPtr.Zero) return;
        var data = new Win32Native.APPBARDATA
        {
            cbSize = Marshal.SizeOf<Win32Native.APPBARDATA>(),
            hWnd = _hwnd,
        };
        Win32Native.SHAppBarMessage(Win32Native.ABM_REMOVE, ref data);
        _appBarRegistered = false;
        _hasAppliedRect = false;
    }

    public void Dispose()
    {
        Unregister();
    }
}
