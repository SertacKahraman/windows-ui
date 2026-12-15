using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using HarmonyShell.Native;

namespace HarmonyShell.Services;

internal sealed record DownloadActivitySnapshot(
    bool IsActive,
    string FileName,
    long BytesDownloaded,
    double BytesPerSecond,
    string PartialPath);

/// <summary>
/// Event-driven Windows Downloads folder watcher (0% idle CPU when no download is in progress).
/// Tracks Chrome/Edge/Firefox/Opera partial files (.crdownload, .part, .opdownload, .download, .tmp),
/// calculates smoothed speed while active, and fires completion events with the final file path.
/// </summary>
internal sealed class DownloadTrackerService : IDisposable
{
    private static readonly Guid FOLDERID_Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    private static readonly string[] PartialSuffixes =
    {
        ".crdownload",
        ".part",
        ".opdownload",
        ".download",
    };

    private sealed class TrackedPartial
    {
        public string Path = string.Empty;
        public string DisplayName = string.Empty;
        public long LastBytes;
        public DateTime LastSampleUtc;
        public DateTime LastGrowthUtc;
        public double SmoothedBps;
    }

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _sampleTimer;
    private readonly Dictionary<string, TrackedPartial> _tracked = new(StringComparer.OrdinalIgnoreCase);

    private FileSystemWatcher? _watcher;
    private bool _enabled;
    private bool _disposed;

    public string DownloadsDirectory { get; }
    public DownloadActivitySnapshot Current { get; private set; } = new(false, string.Empty, 0, 0, string.Empty);

    public event Action<DownloadActivitySnapshot>? ActiveDownloadChanged;
    public event Action<string, string, long>? DownloadCompleted;

    public DownloadTrackerService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        DownloadsDirectory = ResolveDownloadsDirectory();

        _sampleTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(550),
        };
        _sampleTimer.Tick += (_, _) => SampleTrackedDownloads();
    }

    public void Start(bool enabled)
    {
        if (_disposed) return;
        SetEnabled(enabled);
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed) return;
        _enabled = enabled;

        if (!enabled)
        {
            StopWatcher();
            _tracked.Clear();
            _sampleTimer.Stop();
            PublishSnapshot(new DownloadActivitySnapshot(false, string.Empty, 0, 0, string.Empty));
            return;
        }

        EnsureWatcherStarted();
    }

    private void EnsureWatcherStarted()
    {
        if (_watcher != null || !Directory.Exists(DownloadsDirectory)) return;

        try
        {
            var watcher = new FileSystemWatcher(DownloadsDirectory)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
            };

            watcher.Created += OnWatcherFileActivity;
            watcher.Changed += OnWatcherFileActivity;
            watcher.Renamed += OnWatcherRenamed;
            watcher.Deleted += OnWatcherDeleted;
            watcher.EnableRaisingEvents = true;

            _watcher = watcher;
            ShellLogger.Info($"DownloadTrackerService watching '{DownloadsDirectory}' (0 idle CPU).");
        }
        catch (Exception ex)
        {
            ShellLogger.Error("DownloadTrackerService failed to start FileSystemWatcher", ex);
        }
    }

    private void StopWatcher()
    {
        if (_watcher == null) return;
        try
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Created -= OnWatcherFileActivity;
            _watcher.Changed -= OnWatcherFileActivity;
            _watcher.Renamed -= OnWatcherRenamed;
            _watcher.Deleted -= OnWatcherDeleted;
            _watcher.Dispose();
        }
        catch
        {
            // Ignore disposal failure
        }
        _watcher = null;
    }

    private void OnWatcherFileActivity(object sender, FileSystemEventArgs e)
    {
        if (_disposed || !_enabled || string.IsNullOrWhiteSpace(e.FullPath)) return;
        if (!IsPartialDownloadPath(e.FullPath)) return;

        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_disposed || !_enabled) return;
            TrackOrUpdatePartial(e.FullPath);
        }));
    }

    private void OnWatcherRenamed(object sender, RenamedEventArgs e)
    {
        if (_disposed || !_enabled) return;
        string oldPath = e.OldFullPath;
        string newPath = e.FullPath;

        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_disposed || !_enabled) return;

            bool oldWasPartial = IsPartialDownloadPath(oldPath);
            bool newIsPartial = IsPartialDownloadPath(newPath);

            if (oldWasPartial && !newIsPartial)
            {
                _tracked.Remove(oldPath);
                UpdateCurrentAndTimer();
                TryEmitCompleted(newPath);
            }
            else if (oldWasPartial && newIsPartial)
            {
                if (_tracked.Remove(oldPath, out var existing))
                {
                    existing.Path = newPath;
                    existing.DisplayName = CleanDisplayName(newPath);
                    existing.LastGrowthUtc = DateTime.UtcNow;
                    _tracked[newPath] = existing;
                    UpdateCurrentAndTimer();
                }
                else
                {
                    TrackOrUpdatePartial(newPath);
                }
            }
            else if (newIsPartial)
            {
                TrackOrUpdatePartial(newPath);
            }
        }));
    }

    private void OnWatcherDeleted(object sender, FileSystemEventArgs e)
    {
        if (_disposed || !_enabled || string.IsNullOrWhiteSpace(e.FullPath)) return;
        string deletedPath = e.FullPath;

        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_disposed || !_enabled) return;
            if (!_tracked.Remove(deletedPath)) return;

            UpdateCurrentAndTimer();

            // Firefox/Edge sometimes move temp file out and create/rename final file separately
            string candidate = StripPartialSuffix(deletedPath);
            if (!string.Equals(candidate, deletedPath, StringComparison.OrdinalIgnoreCase)
                && File.Exists(candidate))
            {
                try
                {
                    var fi = new FileInfo(candidate);
                    if (fi.Length > 0 && (DateTime.UtcNow - fi.LastWriteTimeUtc).TotalSeconds <= 8.0)
                    {
                        DownloadCompleted?.Invoke(candidate, fi.Name, fi.Length);
                    }
                }
                catch
                {
                    // Ignore transient lock
                }
            }
        }));
    }

    private void TrackOrUpdatePartial(string path)
    {
        if (!File.Exists(path)) return;

        long len = 0;
        try
        {
            var fi = new FileInfo(path);
            len = fi.Length;
            // Ignore tiny unrelated .tmp files unless already tracked
            if (path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                && !_tracked.ContainsKey(path)
                && len < 16 * 1024)
            {
                return;
            }
        }
        catch
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (!_tracked.TryGetValue(path, out var entry))
        {
            entry = new TrackedPartial
            {
                Path = path,
                DisplayName = CleanDisplayName(path),
                LastBytes = len,
                LastSampleUtc = now,
                LastGrowthUtc = now,
                SmoothedBps = 0,
            };
            _tracked[path] = entry;
        }
        else
        {
            UpdateEntrySpeed(entry, len, now);
        }

        if (!_sampleTimer.IsEnabled)
        {
            _sampleTimer.Start();
        }
        UpdateCurrentAndTimer();
    }

    private void SampleTrackedDownloads()
    {
        if (_disposed || !_enabled || _tracked.Count == 0)
        {
            _sampleTimer.Stop();
            return;
        }

        DateTime now = DateTime.UtcNow;
        var toRemove = new List<string>();

        foreach (var kv in _tracked)
        {
            string path = kv.Key;
            var entry = kv.Value;

            if (!File.Exists(path))
            {
                toRemove.Add(path);
                continue;
            }

            try
            {
                var fi = new FileInfo(path);
                UpdateEntrySpeed(entry, fi.Length, now);

                // Ignore paused/abandoned partial files after 16 seconds with no size change
                if ((now - entry.LastGrowthUtc).TotalSeconds > 16.0)
                {
                    toRemove.Add(path);
                }
            }
            catch
            {
                toRemove.Add(path);
            }
        }

        foreach (string rem in toRemove)
        {
            _tracked.Remove(rem);
        }

        UpdateCurrentAndTimer();
    }

    private static void UpdateEntrySpeed(TrackedPartial entry, long currentBytes, DateTime now)
    {
        double dt = (now - entry.LastSampleUtc).TotalSeconds;
        long delta = currentBytes - entry.LastBytes;

        if (delta > 0)
        {
            entry.LastGrowthUtc = now;
            if (dt > 0.05)
            {
                double instantBps = delta / dt;
                entry.SmoothedBps = entry.SmoothedBps <= 1
                    ? instantBps
                    : entry.SmoothedBps * 0.65 + instantBps * 0.35;
            }
        }
        else if (dt > 1.2)
        {
            entry.SmoothedBps *= 0.6;
        }

        entry.LastBytes = currentBytes;
        entry.LastSampleUtc = now;
    }

    private void UpdateCurrentAndTimer()
    {
        if (_tracked.Count == 0)
        {
            _sampleTimer.Stop();
            PublishSnapshot(new DownloadActivitySnapshot(false, string.Empty, 0, 0, string.Empty));
            return;
        }

        if (!_sampleTimer.IsEnabled)
        {
            _sampleTimer.Start();
        }

        var primary = _tracked.Values
            .OrderByDescending(t => t.LastGrowthUtc)
            .First();

        PublishSnapshot(new DownloadActivitySnapshot(
            IsActive: true,
            FileName: primary.DisplayName,
            BytesDownloaded: primary.LastBytes,
            BytesPerSecond: Math.Max(0, primary.SmoothedBps),
            PartialPath: primary.Path));
    }

    private void PublishSnapshot(DownloadActivitySnapshot next)
    {
        if (Current == next) return;
        Current = next;
        ActiveDownloadChanged?.Invoke(next);
    }

    private void TryEmitCompleted(string finalPath)
    {
        try
        {
            if (!File.Exists(finalPath)) return;
            string name = Path.GetFileName(finalPath);
            if (name.StartsWith(".", StringComparison.Ordinal)
                || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            long size = new FileInfo(finalPath).Length;
            if (size <= 0) return;

            DownloadCompleted?.Invoke(finalPath, name, size);
        }
        catch
        {
            // Ignore locked or already deleted final file
        }
    }

    private static bool IsPartialDownloadPath(string path)
    {
        string ext = Path.GetExtension(path);
        if (string.IsNullOrEmpty(ext)) return false;

        foreach (string suffix in PartialSuffixes)
        {
            if (ext.Equals(suffix, StringComparison.OrdinalIgnoreCase)) return true;
        }

        // Chromium Unconfirmed *.crdownload already matched above; allow *.tmp inside Downloads if growing
        return ext.Equals(".tmp", StringComparison.OrdinalIgnoreCase);
    }

    private static string StripPartialSuffix(string path)
    {
        foreach (string suffix in PartialSuffixes)
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return path[..^suffix.Length];
            }
        }
        if (path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
        {
            return path[..^4];
        }
        return path;
    }

    private static string CleanDisplayName(string partialPath)
    {
        string stripped = StripPartialSuffix(partialPath);
        string name = Path.GetFileName(stripped);
        return string.IsNullOrWhiteSpace(name) ? Path.GetFileName(partialPath) : name;
    }

    private static string ResolveDownloadsDirectory()
    {
        try
        {
            Guid downloadsGuid = FOLDERID_Downloads;
            int hr = Win32Native.SHGetKnownFolderPath(ref downloadsGuid, 0, IntPtr.Zero, out IntPtr pPath);
            if (hr == 0 && pPath != IntPtr.Zero)
            {
                try
                {
                    string? resolved = Marshal.PtrToStringUni(pPath);
                    if (!string.IsNullOrWhiteSpace(resolved) && Directory.Exists(resolved))
                    {
                        return resolved;
                    }
                }
                finally
                {
                    Win32Native.CoTaskMemFree(pPath);
                }
            }
        }
        catch
        {
            // Fallback below
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _sampleTimer.Stop();
        StopWatcher();
        _tracked.Clear();
    }
}
