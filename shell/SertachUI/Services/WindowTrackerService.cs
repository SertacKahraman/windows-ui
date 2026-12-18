using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using SertachUI.Models;
using SertachUI.Native;

namespace SertachUI.Services;

internal sealed class TrackedWindowInfo
{
    public IntPtr Hwnd { get; init; }
    public string Title { get; init; } = string.Empty;
    public bool Focused { get; init; }
    public bool Minimized { get; init; }
}

/// <summary>
/// Tracks live top-level Windows applications via SetWinEventHook + EnumWindows,
/// merges them with pinned shortcuts, and executes real launch/focus/minimize/close actions.
/// </summary>
internal sealed class WindowTrackerService : IDisposable
{
    private sealed class TrackedAppEntry
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? ExecutablePath { get; set; }
        public List<IntPtr> Windows { get; } = new();
        public List<TrackedWindowInfo> WindowDetails { get; } = new();
        public IntPtr PrimaryHwnd => Windows.Count > 0 ? Windows[0] : IntPtr.Zero;
        public string? WindowTitle { get; set; }
        public bool Focused { get; set; }
        public bool Minimized { get; set; }
        public PinnedAppRecord? PinnedRecord { get; set; }
    }

    private readonly PinnedAppsStore _pinnedStore;
    private readonly IconExtractor _iconExtractor;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _debounceTimer;
    private readonly DispatcherTimer _reconcileTimer;
    private readonly Win32Native.WinEventDelegate _eventCallback;
    private readonly List<IntPtr> _hooks = new();
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private Dictionary<string, TrackedAppEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<IntPtr> _trackedHwnds = new();
    private List<DockAppDto> _latestApps = new();
    private string _lastAppsFingerprint = string.Empty;
    private ActiveAppDto _activeApp = new();
    private string? _activeAppExecutablePath;
    private IntPtr _lastExternalForeground = IntPtr.Zero;
    private IntPtr _knownStartMenuHwnd = IntPtr.Zero;
    private bool _startMenuForeground;
    private bool _disposed;

    public event Action? AppsChanged;
    public event Action<IntPtr>? StartMenuOpened;
    public event Action? StartMenuClosed;

    public IntPtr LastExternalForegroundWindow => _lastExternalForeground;
    public IReadOnlyList<DockAppDto> CurrentApps => _latestApps;
    public ActiveAppDto CurrentActiveApp => _activeApp;

    public WindowTrackerService(
        PinnedAppsStore pinnedStore,
        IconExtractor iconExtractor,
        Dispatcher dispatcher)
    {
        _pinnedStore = pinnedStore;
        _iconExtractor = iconExtractor;
        _dispatcher = dispatcher;
        _eventCallback = OnWinEvent;

        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(120),
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            RefreshNow();
        };

        _reconcileTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        _reconcileTimer.Tick += (_, _) =>
        {
            if (!_disposed) RefreshNow();
        };
    }

    public void Start()
    {
        uint flags = Win32Native.WINEVENT_OUTOFCONTEXT | Win32Native.WINEVENT_SKIPOWNPROCESS;
        RegisterHook(Win32Native.EVENT_SYSTEM_FOREGROUND, Win32Native.EVENT_SYSTEM_FOREGROUND, flags);
        RegisterHook(Win32Native.EVENT_SYSTEM_MINIMIZESTART, Win32Native.EVENT_SYSTEM_MINIMIZEEND, flags);
        RegisterHook(Win32Native.EVENT_OBJECT_CREATE, Win32Native.EVENT_OBJECT_HIDE, flags);
        RegisterHook(Win32Native.EVENT_OBJECT_NAMECHANGE, Win32Native.EVENT_OBJECT_NAMECHANGE, flags);
        RegisterHook(Win32Native.EVENT_OBJECT_CLOAKED, Win32Native.EVENT_OBJECT_UNCLOAKED, flags);

        RefreshNow();
        _reconcileTimer.Start();
    }

    private void RegisterHook(uint min, uint max, uint flags)
    {
        IntPtr hook = Win32Native.SetWinEventHook(min, max, IntPtr.Zero, _eventCallback, 0, 0, flags);
        if (hook != IntPtr.Zero)
        {
            _hooks.Add(hook);
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return;

        if (eventType == Win32Native.EVENT_SYSTEM_FOREGROUND)
        {
            Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != _ownPid)
            {
                _lastExternalForeground = hwnd;
                if (IsStartMenuWindow(hwnd, pid))
                {
                    _knownStartMenuHwnd = hwnd;
                    _startMenuForeground = true;
                    StartMenuOpened?.Invoke(hwnd);
                }
                else if (_startMenuForeground)
                {
                    _startMenuForeground = false;
                    StartMenuClosed?.Invoke();
                }
            }
        }
        else if (eventType is Win32Native.EVENT_OBJECT_CLOAKED or Win32Native.EVENT_OBJECT_HIDE or Win32Native.EVENT_OBJECT_DESTROY)
        {
            if (hwnd == _knownStartMenuHwnd && _knownStartMenuHwnd != IntPtr.Zero)
            {
                _startMenuForeground = false;
                StartMenuClosed?.Invoke();
                return;
            }
            if (eventType != Win32Native.EVENT_OBJECT_CLOAKED && !_trackedHwnds.Contains(hwnd)) return;
        }
        else if (eventType == Win32Native.EVENT_OBJECT_NAMECHANGE)
        {
            // Ignore thousands of invisible/child title-change events from non-tracked windows
            if (!_trackedHwnds.Contains(hwnd)) return;
        }
        else if (eventType is Win32Native.EVENT_OBJECT_CREATE or Win32Native.EVENT_OBJECT_SHOW)
        {
            // Drop child HWNDs immediately before marshaling to UI dispatcher
            long style = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_STYLE).ToInt64();
            if ((style & Win32Native.WS_CHILD) != 0) return;
        }

        if (!_debounceTimer.IsEnabled)
        {
            _dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                if (!_debounceTimer.IsEnabled) _debounceTimer.Start();
            });
        }
    }

    private bool IsStartMenuWindow(IntPtr hwnd, uint pid)
    {
        if (hwnd == _knownStartMenuHwnd && _knownStartMenuHwnd != IntPtr.Zero) return true;

        var clsSb = new StringBuilder(64);
        Win32Native.GetClassName(hwnd, clsSb, clsSb.Capacity);
        if (!clsSb.ToString().Equals("Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public void RefreshNow()
    {
        if (_disposed) return;

        IntPtr fgHwnd = Win32Native.GetForegroundWindow();
        if (fgHwnd != IntPtr.Zero)
        {
            Win32Native.GetWindowThreadProcessId(fgHwnd, out uint fgPid);
            if (fgPid != _ownPid)
            {
                _lastExternalForeground = fgHwnd;
            }
        }

        var nextEntries = new Dictionary<string, TrackedAppEntry>(StringComparer.OrdinalIgnoreCase);
        var orderedIds = new List<string>();
        var orderedIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newlyObservedRunningIds = new List<string>();

        // 1. Seed pinned apps first in user's saved order
        foreach (var pin in _pinnedStore.PinnedApps)
        {
            string displayName = IsFileExplorerExecutable(pin.ExecutablePath)
                ? Loc.T("system.fileExplorer")
                : pin.Name;
            var entry = new TrackedAppEntry
            {
                Id = pin.Id,
                Name = displayName,
                ExecutablePath = pin.ExecutablePath,
                PinnedRecord = pin,
            };
            nextEntries[pin.Id] = entry;
            orderedIds.Add(pin.Id);
            orderedIdSet.Add(pin.Id);
        }

        // 2. Enumerate real visible user windows
        Win32Native.EnumWindows((hwnd, _) =>
        {
            bool isFocused = hwnd == fgHwnd;
            if (!IsTrackableAppWindow(hwnd, isFocused)) return true;

            Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == _ownPid) return true;

            string title = GetWindowTitle(hwnd);

            string? exePath = Win32Native.GetProcessExecutablePath(pid);
            if (exePath != null && Path.GetFileName(exePath).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                string? uwpChildExe = FindUwpChildExecutablePath(hwnd, pid);
                if (!string.IsNullOrWhiteSpace(uwpChildExe))
                {
                    exePath = uwpChildExe;
                }
            }

            if (string.IsNullOrWhiteSpace(exePath)) return true;

            if (string.IsNullOrWhiteSpace(title))
            {
                title = Path.GetFileNameWithoutExtension(exePath);
            }

            string id = PinnedAppsStore.NormalizeId(exePath);
            bool isMinimized = Win32Native.IsIconic(hwnd);

            if (!nextEntries.TryGetValue(id, out var entry))
            {
                entry = new TrackedAppEntry
                {
                    Id = id,
                    Name = ResolveFriendlyAppName(exePath, title),
                    ExecutablePath = exePath,
                };
                nextEntries[id] = entry;
                newlyObservedRunningIds.Add(id);
            }

            entry.Windows.Add(hwnd);
            entry.WindowDetails.Add(new TrackedWindowInfo
            {
                Hwnd = hwnd,
                Title = title,
                Focused = isFocused,
                Minimized = isMinimized,
            });
            if (isFocused || entry.WindowTitle == null)
            {
                entry.WindowTitle = title;
            }
            if (isFocused)
            {
                entry.Focused = true;
            }
            if (!isMinimized)
            {
                entry.Minimized = false;
            }
            else if (entry.Windows.Count == 1)
            {
                entry.Minimized = true;
            }

            return true;
        }, IntPtr.Zero);

        // EnumWindows follows z-order, so retain existing running-app positions instead of promoting the foreground app.
        foreach (var app in _latestApps)
        {
            if (!app.Pinned && nextEntries.ContainsKey(app.Id) && orderedIdSet.Add(app.Id))
            {
                orderedIds.Add(app.Id);
            }
        }
        foreach (string id in newlyObservedRunningIds)
        {
            if (orderedIdSet.Add(id))
            {
                orderedIds.Add(id);
            }
        }

        // 3. Build DTO list with cached base64 PNG icons
        var dtos = new List<DockAppDto>(orderedIds.Count);
        var nextTracked = new HashSet<IntPtr>();
        var fp = new StringBuilder(512);
        foreach (string id in orderedIds)
        {
            var entry = nextEntries[id];
            foreach (IntPtr h in entry.Windows) nextTracked.Add(h);
            bool running = entry.Windows.Count > 0;
            string? iconPath = entry.PinnedRecord?.IconPath ?? entry.ExecutablePath;
            var iconInfo = running
                ? _iconExtractor.GetIconInfo(entry.PrimaryHwnd, iconPath)
                : _iconExtractor.GetIconInfoForFile(iconPath);

            var dto = new DockAppDto
            {
                Id = entry.Id,
                Name = entry.Name,
                WindowTitle = running ? entry.WindowTitle : null,
                GlyphId = GuessFallbackGlyph(entry.ExecutablePath, entry.Name),
                IconDataUrl = iconInfo.DataUrl,
                IconAccentHex = iconInfo.AccentHex,
                IconFullBleed = iconInfo.IsFullBleed,
                IconLightMono = iconInfo.IsLightMono,
                Pinned = entry.PinnedRecord != null,
                Running = running,
                Focused = running && entry.Focused,
                Minimized = running && entry.Minimized,
                WindowCount = entry.Windows.Count,
            };
            dtos.Add(dto);
            fp.Append(dto.Id).Append('|')
              .Append(dto.Name).Append('|')
              .Append(dto.Pinned ? '1' : '0')
              .Append(dto.Running ? '1' : '0')
              .Append(dto.Focused ? '1' : '0')
              .Append(dto.Minimized ? '1' : '0')
              .Append(dto.WindowCount).Append('|')
              .Append(dto.WindowTitle).Append(';');
        }

        _entries = nextEntries;
        _trackedHwnds = nextTracked;
        _latestApps = dtos;
        UpdateActiveAppInfo();

        fp.Append('#').Append(_activeApp.Name).Append('|').Append(_activeApp.WindowTitle).Append('|')
          .Append(_activeApp.HasActiveWindow ? '1' : '0')
          .Append(_activeApp.IsMaximized ? '1' : '0')
          .Append(_activeApp.IsTopmost ? '1' : '0');

        string nextFingerprint = fp.ToString();
        if (!string.Equals(nextFingerprint, _lastAppsFingerprint, StringComparison.Ordinal))
        {
            _lastAppsFingerprint = nextFingerprint;
            AppsChanged?.Invoke();
        }
    }

    private void UpdateActiveAppInfo()
    {
        IntPtr target = _lastExternalForeground;
        if (target == IntPtr.Zero || !Win32Native.IsWindowVisible(target) || !IsTrackableAppWindow(target, isForeground: true))
        {
            _activeApp = new ActiveAppDto { Name = Loc.T("system.desktop"), HasActiveWindow = false };
            _activeAppExecutablePath = null;
            return;
        }

        Win32Native.GetWindowThreadProcessId(target, out uint pid);
        if (pid == 0 || pid == _ownPid)
        {
            _activeApp = new ActiveAppDto { Name = Loc.T("system.desktop"), HasActiveWindow = false };
            _activeAppExecutablePath = null;
            return;
        }

        string title = GetWindowTitle(target);
        string? exePath = Win32Native.GetProcessExecutablePath(pid);
        if (exePath != null && Path.GetFileName(exePath).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            string? childExe = FindUwpChildExecutablePath(target, pid);
            if (!string.IsNullOrWhiteSpace(childExe)) exePath = childExe;
        }

        long exStyle = Win32Native.GetWindowLongPtr(target, Win32Native.GWL_EXSTYLE).ToInt64();
        bool isTopmost = (exStyle & Win32Native.WS_EX_TOPMOST) != 0;
        bool isMaximized = Win32Native.IsZoomed(target);

        _activeAppExecutablePath = exePath;
        _activeApp = new ActiveAppDto
        {
            Name = !string.IsNullOrWhiteSpace(exePath)
                ? ResolveFriendlyAppName(exePath, title)
                : (string.IsNullOrWhiteSpace(title) ? Loc.T("system.desktop") : title),
            WindowTitle = title,
            HasActiveWindow = true,
            IsTopmost = isTopmost,
            IsMaximized = isMaximized,
        };
    }

    public void SnapActiveWindow(string mode)
    {
        IntPtr hwnd = _lastExternalForeground;
        if (hwnd == IntPtr.Zero || !Win32Native.IsWindowVisible(hwnd)) return;

        var wa = MonitorService.GetMonitorForWindow(hwnd).WorkingArea;

        if (mode == "maximize")
        {
            Win32Native.ShowWindow(hwnd, Win32Native.IsZoomed(hwnd) ? Win32Native.SW_RESTORE : Win32Native.SW_MAXIMIZE);
            Win32Native.SetForegroundWindow(hwnd);
            ScheduleRefresh();
            return;
        }

        if (mode == "minimize")
        {
            Win32Native.ShowWindow(hwnd, Win32Native.SW_MINIMIZE);
            ScheduleRefresh();
            return;
        }

        if (mode == "close")
        {
            Win32Native.PostMessage(hwnd, Win32Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            ScheduleRefresh();
            return;
        }

        if (Win32Native.IsIconic(hwnd) || Win32Native.IsZoomed(hwnd))
        {
            Win32Native.ShowWindow(hwnd, Win32Native.SW_RESTORE);
        }

        int x = wa.Left;
        int y = wa.Top;
        int w = wa.Width;
        int h = wa.Height;

        switch (mode)
        {
            case "left":
                w = wa.Width / 2;
                break;
            case "right":
                w = wa.Width / 2;
                x = wa.Left + w;
                break;
            case "center":
                w = (int)(wa.Width * 0.76);
                h = (int)(wa.Height * 0.80);
                x = wa.Left + (wa.Width - w) / 2;
                y = wa.Top + (wa.Height - h) / 2;
                break;
        }

        Win32Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, Win32Native.SWP_NOZORDER | Win32Native.SWP_SHOWWINDOW);
        Win32Native.SetForegroundWindow(hwnd);
        ScheduleRefresh();
    }

    public void ToggleActiveWindowTopmost()
    {
        IntPtr hwnd = _lastExternalForeground;
        if (hwnd == IntPtr.Zero || !Win32Native.IsWindowVisible(hwnd)) return;

        long exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
        bool isTopmost = (exStyle & Win32Native.WS_EX_TOPMOST) != 0;

        Win32Native.SetWindowPos(
            hwnd,
            isTopmost ? Win32Native.HWND_NOTOPMOST : Win32Native.HWND_TOPMOST,
            0, 0, 0, 0,
            Win32Native.SWP_NOMOVE | Win32Native.SWP_NOSIZE | Win32Native.SWP_NOACTIVATE);

        UpdateActiveAppInfo();
        AppsChanged?.Invoke();
    }

    public void OpenActiveAppFolder()
    {
        if (string.IsNullOrWhiteSpace(_activeAppExecutablePath) || !File.Exists(_activeAppExecutablePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{_activeAppExecutablePath}\"",
                UseShellExecute = true,
            });
        }
        catch
        {
            // Ignore
        }
    }

    public DockAppDto? FindApp(string appId) =>
        _latestApps.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));

    public (string AppName, IReadOnlyList<TrackedWindowInfo> Windows) GetAppWindows(string appId)
    {
        if (!_entries.TryGetValue(appId, out var entry))
        {
            return (string.Empty, Array.Empty<TrackedWindowInfo>());
        }
        return (entry.Name, entry.WindowDetails.ToList());
    }

    public void ActivateWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32Native.IsWindowVisible(hwnd)) return;
        if (TryLaunchTaskManagerThroughShell(hwnd))
        {
            _lastExternalForeground = hwnd;
            ScheduleRefresh();
            return;
        }

        RestoreAndFocusWindow(hwnd);
        _lastExternalForeground = hwnd;
        ScheduleRefresh();
    }

    private static void RestoreAndFocusWindow(IntPtr hwnd)
    {
        Win32Native.AllowSetForegroundWindow(Win32Native.ASFW_ANY);
        if (Win32Native.IsIconic(hwnd))
        {
            Win32Native.ShowWindow(hwnd, Win32Native.SW_RESTORE);
        }
        Win32Native.BringWindowToTop(hwnd);
        if (!Win32Native.SetForegroundWindow(hwnd))
        {
            ShellLogger.Info($"SetForegroundWindow failed for hwnd=0x{hwnd.ToInt64():X}");
        }
    }

    /// <summary>
    /// Focuses the running window that owns the active GSMTC media session (matching exact track title
    /// across multi-window browsers first, then matching by AUMID/exe/friendly app name).
    /// </summary>
    public bool TryFocusMediaSourceWindow(string? sourceAumid, string? friendlySourceName, string? trackTitle)
    {
        string aumidLower = (sourceAumid ?? string.Empty).ToLowerInvariant();
        string friendlyLower = (friendlySourceName ?? string.Empty).ToLowerInvariant();
        string titleHint = (trackTitle ?? string.Empty).Trim();

        // Derive clean executable stem hint from AUMID (e.g. "SpotifyAB.SpotifyMusic...!Spotify" -> "spotify", "chrome.exe" -> "chrome")
        string stemHint = string.Empty;
        if (!string.IsNullOrWhiteSpace(aumidLower))
        {
            string beforeBang = aumidLower.Split('!')[0];
            string afterBang = aumidLower.Contains('!') ? aumidLower.Split('!').Last() : string.Empty;
            stemHint = Path.GetFileNameWithoutExtension(beforeBang);
            if (stemHint.Contains('_')) stemHint = stemHint.Split('_')[0];
            if (stemHint.Contains('.')) stemHint = stemHint.Split('.').Last();
            if (string.IsNullOrWhiteSpace(stemHint) && !string.IsNullOrWhiteSpace(afterBang))
            {
                stemHint = afterBang;
            }
        }

        // 1. Exact window-title match (finds the exact Chrome/Edge window playing a YouTube video!)
        if (titleHint.Length >= 4)
        {
            string shortTitle = titleHint.Length > 28 ? titleHint.Substring(0, 28) : titleHint;
            foreach (var entry in _entries.Values)
            {
                if (entry.WindowDetails.Count == 0) continue;
                foreach (var win in entry.WindowDetails)
                {
                    if (!string.IsNullOrWhiteSpace(win.Title)
                        && win.Title.Contains(shortTitle, StringComparison.OrdinalIgnoreCase))
                    {
                        ActivateWindow(win.Hwnd);
                        return true;
                    }
                }
            }
        }

        // 2. Executable stem / AUMID / friendly app name match
        foreach (var entry in _entries.Values)
        {
            if (entry.Windows.Count == 0) continue;
            string exeStem = string.IsNullOrWhiteSpace(entry.ExecutablePath)
                ? string.Empty
                : Path.GetFileNameWithoutExtension(entry.ExecutablePath).ToLowerInvariant();
            string entryName = entry.Name.ToLowerInvariant();
            string entryId = entry.Id.ToLowerInvariant();

            bool matches =
                (!string.IsNullOrEmpty(stemHint) && (exeStem == stemHint || exeStem.Contains(stemHint) || entryId.Contains(stemHint)))
                || (!string.IsNullOrEmpty(friendlyLower) && (entryName.Contains(friendlyLower) || exeStem.Contains(friendlyLower)))
                || (aumidLower.Contains("edge") && exeStem == "msedge")
                || (aumidLower.Contains("chrome") && exeStem == "chrome")
                || (aumidLower.Contains("spotify") && exeStem == "spotify");

            if (matches)
            {
                ActivateWindow(entry.PrimaryHwnd);
                return true;
            }
        }

        return false;
    }

    public void CloseWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        TryCloseWindow(hwnd);
        ScheduleRefresh();
    }

    public void ActivateApp(string appId)
    {
        if (!_entries.TryGetValue(appId, out var entry)) return;

        if (entry.Windows.Count == 0)
        {
            LaunchApp(entry);
            return;
        }

        IntPtr targetHwnd = entry.PrimaryHwnd;
        IntPtr fg = Win32Native.GetForegroundWindow();

        // If already focused (or was the active window just before clicking our navbar), minimize it
        bool wasActive = entry.Windows.Contains(fg) || entry.Windows.Contains(_lastExternalForeground) && entry.Focused;
        if (IsTaskManagerWindow(targetHwnd))
        {
            if (wasActive && !Win32Native.IsIconic(targetHwnd))
            {
                Win32Native.ShowWindow(targetHwnd, Win32Native.SW_MINIMIZE);
            }
            else
            {
                TryLaunchTaskManagerThroughShell(targetHwnd);
            }
            ScheduleRefresh();
            return;
        }

        if (wasActive && !Win32Native.IsIconic(targetHwnd))
        {
            Win32Native.ShowWindow(targetHwnd, Win32Native.SW_MINIMIZE);
            ScheduleRefresh();
            return;
        }

        RestoreAndFocusWindow(targetHwnd);
        _lastExternalForeground = targetHwnd;
        ScheduleRefresh();
    }

    public void CloseApp(string appId)
    {
        if (!_entries.TryGetValue(appId, out var entry)) return;

        foreach (IntPtr hwnd in entry.Windows)
        {
            TryCloseWindow(hwnd);
        }
        ScheduleRefresh();
    }

    private static void TryCloseWindow(IntPtr hwnd)
    {
        if (Win32Native.PostMessage(hwnd, Win32Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero)) return;

        int error = Marshal.GetLastWin32Error();
        if (IsTaskManagerWindow(hwnd) && error == 5)
        {
            ShellLogger.Info($"Task Manager close blocked by Windows integrity levels for hwnd=0x{hwnd.ToInt64():X}.");
            System.Windows.MessageBox.Show(
                "Görev Yöneticisi yüksek yetkiyle çalışıyor. UAC kullanmadan dock üzerinden kapatılamaz; kendi penceresinden kapatın.",
                "Görev Yöneticisi",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        ShellLogger.Error($"WM_CLOSE failed for hwnd=0x{hwnd.ToInt64():X}, error={error}.");
    }

    private static bool IsTaskManagerWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
        string? targetPath = Win32Native.GetProcessExecutablePath(pid);
        return string.Equals(Path.GetFileName(targetPath), "Taskmgr.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryLaunchTaskManagerThroughShell(IntPtr hwnd)
    {
        if (!IsTaskManagerWindow(hwnd)) return false;

        Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
        string targetPath = Win32Native.GetProcessExecutablePath(pid)
            ?? Path.Combine(Environment.SystemDirectory, "Taskmgr.exe");
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = targetPath,
                UseShellExecute = true,
            });
            ShellLogger.Info($"Requested Task Manager activation through Windows Shell for hwnd=0x{hwnd.ToInt64():X}.");
        }
        catch (Exception ex)
        {
            ShellLogger.Error("Could not activate Task Manager through Windows Shell.", ex);
        }

        return true;
    }

    public void TogglePin(string appId)
    {
        if (!_entries.TryGetValue(appId, out var entry)) return;
        _pinnedStore.TogglePin(entry.Id, entry.Name, entry.ExecutablePath);
        RefreshNow();
    }

    public void ReorderPinnedApps(IReadOnlyList<string> orderedIds)
    {
        if (_pinnedStore.ReorderPinned(orderedIds))
        {
            RefreshNow();
        }
    }

    public void PinAppAt(string appId, int targetIndex)
    {
        if (!_entries.TryGetValue(appId, out var entry)) return;
        if (_pinnedStore.PinAppAt(entry.Id, entry.Name, entry.ExecutablePath, targetIndex))
        {
            RefreshNow();
        }
    }

    public void TogglePinFromFilePath(string filePath)
    {
        _pinnedStore.TogglePinFromFilePath(filePath);
        RefreshNow();
    }

    private void LaunchApp(TrackedAppEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.ExecutablePath)) return;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = entry.ExecutablePath,
                Arguments = entry.PinnedRecord?.Arguments ?? string.Empty,
                WorkingDirectory = entry.PinnedRecord?.WorkingDirectory ?? Path.GetDirectoryName(entry.ExecutablePath) ?? string.Empty,
                UseShellExecute = true,
            };
            Process.Start(psi);
        }
        catch
        {
            // Ignore launch failures (e.g. elevated / moved target)
        }
    }

    private void ScheduleRefresh()
    {
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        });
    }

    private static bool IsTrackableAppWindow(IntPtr hwnd, bool isForeground = false)
    {
        if (!Win32Native.IsWindowVisible(hwnd)) return false;

        if (!isForeground)
        {
            long exStyle = Win32Native.GetWindowLongPtr(hwnd, Win32Native.GWL_EXSTYLE).ToInt64();
            bool isAppWindow = (exStyle & Win32Native.WS_EX_APPWINDOW) != 0;
            bool isToolWindow = (exStyle & Win32Native.WS_EX_TOOLWINDOW) != 0;
            if (isToolWindow && !isAppWindow) return false;

            if (!isAppWindow && Win32Native.GetWindow(hwnd, Win32Native.GW_OWNER) != IntPtr.Zero)
            {
                return false;
            }
        }

        // Skip cloaked UWP background windows (Settings/Search/Start hosts)
        if (Win32Native.DwmGetWindowAttribute(hwnd, Win32Native.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        string className = GetWindowClassName(hwnd);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "ForegroundStaging")
        {
            return false;
        }

        if (Win32Native.GetWindowRect(hwnd, out var rect))
        {
            if ((rect.Right - rect.Left) <= 1 || (rect.Bottom - rect.Top) <= 1) return false;
        }

        return true;
    }

    private static string? FindUwpChildExecutablePath(IntPtr hostHwnd, uint hostPid)
    {
        string? childExe = null;
        Win32Native.EnumChildWindows(hostHwnd, (child, _) =>
        {
            Win32Native.GetWindowThreadProcessId(child, out uint childPid);
            if (childPid != 0 && childPid != hostPid)
            {
                childExe = Win32Native.GetProcessExecutablePath(childPid);
                if (!string.IsNullOrWhiteSpace(childExe)) return false;
            }
            return true;
        }, IntPtr.Zero);
        return childExe;
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        int len = Win32Native.GetWindowTextLength(hwnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        Win32Native.GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        Win32Native.GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static bool IsFileExplorerExecutable(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        return Path.GetFileNameWithoutExtension(exePath)
            .Equals("explorer", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveFriendlyAppName(string exePath, string windowTitle)
    {
        string fileName = Path.GetFileNameWithoutExtension(exePath);
        if (fileName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return Loc.T("system.fileExplorer");
        if (fileName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return windowTitle;
        if (fileName.Equals("Code", StringComparison.OrdinalIgnoreCase)) return "VS Code";
        if (fileName.Equals("msedge", StringComparison.OrdinalIgnoreCase)) return "Microsoft Edge";
        if (fileName.Equals("chrome", StringComparison.OrdinalIgnoreCase)) return "Google Chrome";
        if (fileName.Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase)) return "Terminal";

        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            if (!string.IsNullOrWhiteSpace(info.FileDescription) && info.FileDescription.Length <= 32)
            {
                return info.FileDescription.Trim();
            }
            if (!string.IsNullOrWhiteSpace(info.ProductName) && info.ProductName.Length <= 32)
            {
                return info.ProductName.Trim();
            }
        }
        catch
        {
            // Fall back to exe file name
        }

        return fileName;
    }

    private static string GuessFallbackGlyph(string? exePath, string name)
    {
        string combined = $"{exePath} {name}".ToLowerInvariant();
        if (combined.Contains("explorer") || combined.Contains("dosya")) return "files";
        if (combined.Contains("chrome") || combined.Contains("edge") || combined.Contains("firefox") || combined.Contains("brave")) return "browser";
        if (combined.Contains("code")) return "vscode";
        if (combined.Contains("terminal") || combined.Contains("powershell") || combined.Contains("cmd")) return "terminal";
        if (combined.Contains("spotify") || combined.Contains("music")) return "spotify";
        if (combined.Contains("mail") || combined.Contains("outlook")) return "mail";
        if (combined.Contains("setting") || combined.Contains("ayar")) return "settings";
        if (combined.Contains("store")) return "store";
        if (combined.Contains("calendar") || combined.Contains("takvim")) return "calendar";
        if (combined.Contains("discord") || combined.Contains("whatsapp") || combined.Contains("telegram")) return "messages";
        if (combined.Contains("notepad") || combined.Contains("word") || combined.Contains("wps")) return "notes";
        return "files";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceTimer.Stop();
        _reconcileTimer.Stop();
        foreach (IntPtr hook in _hooks)
        {
            Win32Native.UnhookWinEvent(hook);
        }
        _hooks.Clear();
    }
}
