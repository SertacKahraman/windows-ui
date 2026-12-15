using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using HarmonyShell.Native;
using HarmonyShell.Services;
using Microsoft.Web.WebView2.Core;

namespace HarmonyShell.Windows;

/// <summary>
/// Full-desktop transparent surface hosting macOS-style desktop icons (right) and widgets (top-left).
/// Uses GWLP_HWNDPARENT = Progman + WM_WINDOWPOSCHANGING(HWND_BOTTOM) so it ALWAYS stays strictly
/// behind all normal application windows while surviving Win+D (Show Desktop).
/// </summary>
public partial class DesktopSurfaceWindow : Window
{
    private readonly ShellController _controller;
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;
    private readonly DispatcherTimer _outboundDragTimer;
    private IntPtr _hwnd;
    private bool _webViewReady;
    private bool _disposed;
    private bool _isRunningNativeOleDrag;
    private string[]? _activeDragPaths;

    internal DesktopSurfaceWindow(ShellController controller)
    {
        InitializeComponent();
        _controller = controller;

        var mon = MonitorService.GetTargetMonitor();
        Left = mon.DipLeft;
        Top = mon.DipTop + AppBarManager.TopBarDipHeight;
        Width = mon.DipWidth;
        Height = Math.Max(200, mon.DipHeight - AppBarManager.TopBarDipHeight);

        _outboundDragTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(25),
        };
        _outboundDragTimer.Tick += OnOutboundDragTick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closing += (_, _) =>
        {
            _disposed = true;
            _outboundDragTimer.Stop();
        };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ShellLogger.Info($"DesktopSurfaceWindow SourceInitialized hwnd=0x{_hwnd.ToInt64():X}");

        // Hide from Alt+Tab
        long ex = Win32Native.GetWindowLongPtr(_hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        Win32Native.SetWindowLongPtr(
            _hwnd,
            Win32Native.GWL_EXSTYLE,
            new IntPtr(ex | Win32Native.WS_EX_TOOLWINDOW));

        // Pure 100% transparent DWM frame so the real Windows wallpaper shines through crystal-clear
        Win32Native.SetTransparentSurface(_hwnd, acrylic: false, 0);

        // Set Progman as Win32 owner so Win+D never minimizes our desktop surface
        IntPtr progman = DesktopGuard.FindProgmanWindow();
        if (progman != IntPtr.Zero)
        {
            Win32Native.SetWindowLongPtr(_hwnd, Win32Native.GWLP_HWNDPARENT, progman);
        }

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        PositionToDesktop();

        _controller.RegisterDesktopSurface(
            PostStateJson,
            PositionToDesktop,
            BeginTrackInternalDrag,
            StopTrackInternalDrag,
            ExecuteNativeOleDrag);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            PositionToDesktop();
            await InitializeWebViewAsync();
            PositionToDesktop();
            _controller.SendFullState(ShellSurface.Desktop);
        }
        catch (Exception ex)
        {
            ShellLogger.Error("DesktopSurfaceWindow OnLoaded failed", ex);
        }
    }

    private async Task InitializeWebViewAsync()
    {
        WebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        WebView.AllowExternalDrop = true;
        var env = await NavbarWindow.GetSharedWebViewEnvironmentAsync();
        await WebView.EnsureCoreWebView2Async(env);

        var core = WebView.CoreWebView2;
        core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = _controller.UseDevServer;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsBuiltInErrorPageEnabled = false;

        core.WebMessageReceived += (_, args) =>
        {
            List<string>? droppedPaths = null;
            if (args.AdditionalObjects is { Count: > 0 } extras)
            {
                droppedPaths = new List<string>(extras.Count);
                foreach (object? obj in extras)
                {
                    if (obj is CoreWebView2File file && !string.IsNullOrWhiteSpace(file.Path))
                    {
                        droppedPaths.Add(file.Path);
                    }
                }
            }
            _controller.HandleBridgeMessage(args.WebMessageAsJson, droppedPaths);
        };
        core.NavigationCompleted += (_, navArgs) =>
        {
            ShellLogger.Info($"DesktopSurface NavigationCompleted success={navArgs.IsSuccess} status={navArgs.WebErrorStatus}");
            if (navArgs.IsSuccess)
            {
                _controller.SendFullState(ShellSurface.Desktop);
            }
        };

        string? distPath = ShellController.LocateUiDistFolder();
        if (!_controller.UseDevServer && distPath != null)
        {
            core.SetVirtualHostNameToFolderMapping(
                "harmonyshell.local",
                distPath,
                CoreWebView2HostResourceAccessKind.Allow);
            core.Navigate("https://harmonyshell.local/index.html?mode=desktop");
        }
        else
        {
            core.Navigate("http://localhost:5173/?mode=desktop");
        }

        _webViewReady = true;
    }

    public void PositionToDesktop()
    {
        if (_hwnd == IntPtr.Zero || _disposed) return;

        var mon = MonitorService.GetTargetMonitor();
        double scaleX = mon.DpiScaleX;
        double scaleY = mon.DpiScaleY;
        bool inverted = _controller.PinnedStore.Settings.InvertedLayout;
        int barOffset = (int)Math.Round(AppBarManager.TopBarDipHeight * scaleY);
        int physX = mon.Bounds.Left;
        int physY = inverted ? mon.Bounds.Top : (mon.Bounds.Top + barOffset);
        int physW = mon.Bounds.Width;
        int physH = Math.Max(200, mon.Bounds.Height - barOffset);

        // Move HWND to target monitor first so cross-monitor DPI changes update cleanly
        Win32Native.SetWindowPos(
            _hwnd,
            Win32Native.HWND_BOTTOM,
            physX,
            physY,
            physW,
            physH,
            Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW);

        Left = physX / scaleX;
        Top = physY / scaleY;
        Width = physW / scaleX;
        Height = physH / scaleY;

        Win32Native.SetWindowPos(
            _hwnd,
            Win32Native.HWND_BOTTOM,
            physX,
            physY,
            physW,
            physH,
            Win32Native.SWP_NOACTIVATE | Win32Native.SWP_SHOWWINDOW);
    }

    private void PostStateJson(string json)
    {
        if (!_webViewReady || _disposed || WebView.CoreWebView2 == null) return;
        WebView.CoreWebView2.PostWebMessageAsJson(json);
    }

    public void BeginTrackInternalDrag(IReadOnlyList<string> sourcePaths)
    {
        if (_disposed || _isRunningNativeOleDrag) return;
        var valid = sourcePaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (valid.Length == 0)
        {
            StopTrackInternalDrag();
            return;
        }

        _activeDragPaths = valid;
        _outboundDragTimer.Start();
    }

    public void StopTrackInternalDrag()
    {
        _outboundDragTimer.Stop();
        _activeDragPaths = null;
    }

    private void OnOutboundDragTick(object? sender, EventArgs e)
    {
        if (_disposed || _isRunningNativeOleDrag || _activeDragPaths is not { Length: > 0 })
        {
            StopTrackInternalDrag();
            return;
        }

        // Stop immediately if left mouse button was released
        if ((Win32Native.GetAsyncKeyState(Win32Native.VK_LBUTTON) & 0x8000) == 0)
        {
            StopTrackInternalDrag();
            return;
        }

        if (!Win32Native.GetCursorPos(out var pt)) return;
        IntPtr under = Win32Native.WindowFromPoint(pt);
        if (!IsExternalDropCandidateWindow(under)) return;

        // Cursor entered an external application window (e.g., File Explorer) ->
        // ask JS to release pointer capture & hide CSS drag ghost, then hand off to native OLE DoDragDrop!
        StopTrackInternalDrag();
        PostStateJson("{\"type\":\"desktop:handoffNativeDrag\"}");
    }

    private bool IsExternalDropCandidateWindow(IntPtr underHwnd)
    {
        if (underHwnd == IntPtr.Zero || underHwnd == _hwnd) return false;
        if (_hwnd != IntPtr.Zero && Win32Native.IsChild(_hwnd, underHwnd)) return false;

        IntPtr root = Win32Native.GetAncestor(underHwnd, Win32Native.GA_ROOT);
        if (root == IntPtr.Zero) root = underHwnd;
        if (root == _hwnd) return false;

        Win32Native.GetWindowThreadProcessId(root, out uint rootPid);
        if (rootPid == 0 || rootPid == _ownProcessId) return false;

        var cls = new StringBuilder(64);
        Win32Native.GetClassName(root, cls, cls.Capacity);
        string className = cls.ToString();
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        return true;
    }

    public void ExecuteNativeOleDrag(IReadOnlyList<string> sourcePaths)
    {
        if (_disposed || _isRunningNativeOleDrag)
        {
            PostStateJson("{\"type\":\"desktop:nativeDragEnded\"}");
            return;
        }
        StopTrackInternalDrag();

        // Only start OLE drag if user is still physically holding the left mouse button
        if ((Win32Native.GetAsyncKeyState(Win32Native.VK_LBUTTON) & 0x8000) == 0)
        {
            PostStateJson("{\"type\":\"desktop:nativeDragEnded\"}");
            return;
        }

        string[] validPaths = sourcePaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (validPaths.Length == 0)
        {
            PostStateJson("{\"type\":\"desktop:nativeDragEnded\"}");
            return;
        }

        _isRunningNativeOleDrag = true;
        try
        {
            Win32Native.ReleaseCapture();
            ShellLogger.Info($"DesktopSurfaceWindow: starting native Shell drag ({validPaths.Length} items)");

            if (!TryRunShellDragDrop(validPaths, out uint shellEffect))
            {
                var dataObj = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, validPaths);
                var wpfEffect = System.Windows.DragDrop.DoDragDrop(
                    this,
                    dataObj,
                    System.Windows.DragDropEffects.Move
                    | System.Windows.DragDropEffects.Copy
                    | System.Windows.DragDropEffects.Link);
                ShellLogger.Info($"DesktopSurfaceWindow: fallback WPF OLE drag finished (effect={wpfEffect})");
            }
            else
            {
                ShellLogger.Info($"DesktopSurfaceWindow: native Shell drag finished (effect={shellEffect})");
            }
        }
        catch (Exception ex)
        {
            ShellLogger.Error("DesktopSurfaceWindow native OLE drag failed", ex);
        }
        finally
        {
            _isRunningNativeOleDrag = false;
            _controller.DesktopItems.RefreshNow();
            PostStateJson("{\"type\":\"desktop:nativeDragEnded\"}");
            _ = Task.Delay(320).ContinueWith(_ =>
            {
                if (!_disposed)
                {
                    Dispatcher.BeginInvoke(() => _controller.DesktopItems.RefreshNow());
                }
            });
        }
    }

    private bool TryRunShellDragDrop(string[] paths, out uint effect)
    {
        effect = 0;
        var pidls = new List<IntPtr>(paths.Length);
        Win32Native.IShellItemArray? itemArray = null;
        object? rawDataObj = null;
        object? rawDragHelper = null;

        try
        {
            foreach (string path in paths)
            {
                if (Win32Native.SHParseDisplayName(path, IntPtr.Zero, out IntPtr pidl, 0, out _) == 0
                    && pidl != IntPtr.Zero)
                {
                    pidls.Add(pidl);
                }
            }
            if (pidls.Count == 0) return false;

            int hr = Win32Native.SHCreateShellItemArrayFromIDLists(
                (uint)pidls.Count,
                pidls.ToArray(),
                out itemArray);
            if (hr < 0 || itemArray == null) return false;

            Guid bhid = Win32Native.BHID_DataObject;
            Guid iid = Win32Native.IID_IDataObject;
            hr = itemArray.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out rawDataObj);
            if (hr < 0 || rawDataObj is not System.Runtime.InteropServices.ComTypes.IDataObject shellDataObj)
            {
                return false;
            }

            // Attach the item's crisp translucent icon + Windows 11 "Move to / Copy to" DropDescription badge
            AttachShellDragImage(paths, shellDataObj, out rawDragHelper);

            uint allowed = Win32Native.DROPEFFECT_COPY
                | Win32Native.DROPEFFECT_MOVE
                | Win32Native.DROPEFFECT_LINK;
            hr = Win32Native.SHDoDragDrop(IntPtr.Zero, shellDataObj, IntPtr.Zero, allowed, out effect);
            return hr >= 0;
        }
        catch (Exception ex)
        {
            ShellLogger.Error("TryRunShellDragDrop failed, will fall back to WPF DoDragDrop", ex);
            return false;
        }
        finally
        {
            if (rawDragHelper != null && Marshal.IsComObject(rawDragHelper))
            {
                Marshal.ReleaseComObject(rawDragHelper);
            }
            if (rawDataObj != null && Marshal.IsComObject(rawDataObj))
            {
                Marshal.ReleaseComObject(rawDataObj);
            }
            if (itemArray != null && Marshal.IsComObject(itemArray))
            {
                Marshal.ReleaseComObject(itemArray);
            }
            foreach (IntPtr pidl in pidls)
            {
                Win32Native.CoTaskMemFree(pidl);
            }
        }
    }

    private void AttachShellDragImage(
        string[] paths,
        System.Runtime.InteropServices.ComTypes.IDataObject dataObj,
        out object? helperComObject)
    {
        helperComObject = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Type? helperType = Type.GetTypeFromCLSID(Win32Native.CLSID_DragDropHelper);
            if (helperType == null) return;
            helperComObject = Activator.CreateInstance(helperType);
            if (helperComObject is not Win32Native.IDragSourceHelper2 dragHelper) return;

            dragHelper.SetFlags(Win32Native.DSH_ALLOWDROPDESCRIPTIONTEXT);

            const int canvasSize = 96;
            hBitmap = CreateDragPreviewHBitmap(paths, canvasSize);
            if (hBitmap == IntPtr.Zero) return;

            var shdi = new Win32Native.SHDRAGIMAGE
            {
                sizeDragImage = new Win32Native.PSIZE { x = canvasSize, y = canvasSize },
                ptOffset = new Win32Native.POINT { X = canvasSize / 2, Y = canvasSize / 2 },
                hbmpDragImage = hBitmap,
                crColorKey = Win32Native.CLR_NONE,
            };

            int hr = dragHelper.InitializeFromBitmap(ref shdi, dataObj);
            ShellLogger.Info($"DesktopSurfaceWindow: IDragSourceHelper2.InitializeFromBitmap hr=0x{hr:X}");
            if (hr >= 0)
            {
                // Ownership of hBitmap transferred to Windows Shell drag helper
                hBitmap = IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            ShellLogger.Error("AttachShellDragImage failed", ex);
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
            {
                Win32Native.DeleteObject(hBitmap);
            }
        }
    }

    private IntPtr CreateDragPreviewHBitmap(string[] paths, int canvasSize)
    {
        using var canvas = new System.Drawing.Bitmap(
            canvasSize,
            canvasSize,
            System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = System.Drawing.Graphics.FromImage(canvas);
        g.Clear(System.Drawing.Color.Transparent);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

        // Decode the primary dragged desktop item's cached high-res icon PNG (instant, zero disk I/O)
        System.Drawing.Bitmap? iconBmp = null;
        try
        {
            var desktopItem = _controller.DesktopItems.CurrentItems
                .FirstOrDefault(i => string.Equals(i.Path, paths[0], StringComparison.OrdinalIgnoreCase));
            string? dataUrl = desktopItem?.IconDataUrl;
            const string prefix = "base64,";
            if (!string.IsNullOrWhiteSpace(dataUrl))
            {
                int idx = dataUrl.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    byte[] bytes = Convert.FromBase64String(dataUrl.Substring(idx + prefix.Length));
                    using var ms = new MemoryStream(bytes);
                    iconBmp = new System.Drawing.Bitmap(ms);
                }
            }

            if (iconBmp != null)
            {
                const int iconSize = 68;
                int offset = (canvasSize - iconSize) / 2;
                g.DrawImage(iconBmp, new System.Drawing.Rectangle(offset, offset, iconSize, iconSize));
            }
            else
            {
                // Clean fallback badge if icon wasn't cached
                using var bgBrush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(215, 36, 44, 58));
                g.FillEllipse(bgBrush, 18, 18, canvasSize - 36, canvasSize - 36);
            }

            // For multi-file drags, draw a crisp blue count pill in the bottom-right corner
            if (paths.Length > 1)
            {
                string countText = paths.Length.ToString();
                using var badgeBrush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(245, 10, 132, 255));
                using var badgeBorder = new System.Drawing.Pen(System.Drawing.Color.FromArgb(230, 255, 255, 255), 1.5f);
                using var font = new System.Drawing.Font("Segoe UI", 10f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point);
                var textSize = g.MeasureString(countText, font);
                float pillW = Math.Max(24f, textSize.Width + 10f);
                float pillH = 22f;
                float pillX = canvasSize - pillW - 6f;
                float pillY = canvasSize - pillH - 6f;
                g.FillEllipse(badgeBrush, pillX, pillY, pillW, pillH);
                g.DrawEllipse(badgeBorder, pillX, pillY, pillW, pillH);
                using var textBrush = new System.Drawing.SolidBrush(System.Drawing.Color.White);
                using var sf = new System.Drawing.StringFormat
                {
                    Alignment = System.Drawing.StringAlignment.Center,
                    LineAlignment = System.Drawing.StringAlignment.Center,
                };
                g.DrawString(
                    countText,
                    font,
                    textBrush,
                    new System.Drawing.RectangleF(pillX, pillY, pillW, pillH),
                    sf);
            }
        }
        finally
        {
            iconBmp?.Dispose();
        }

        return canvas.GetHbitmap(System.Drawing.Color.FromArgb(0));
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)Win32Native.WM_DPICHANGED)
        {
            MonitorService.Current?.NotifyDpiChanged();
        }
        if (msg == Win32Native.WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
        {
            // Force strictly behind all normal application windows at all times
            var wp = Marshal.PtrToStructure<Win32Native.WINDOWPOS>(lParam);
            wp.hwndInsertAfter = Win32Native.HWND_BOTTOM;
            wp.flags &= ~Win32Native.SWP_NOZORDER;
            Marshal.StructureToPtr(wp, lParam, false);
        }
        return IntPtr.Zero;
    }
}
