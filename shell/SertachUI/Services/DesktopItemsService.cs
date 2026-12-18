using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using SertachUI.Models;
using SertachUI.Native;

namespace SertachUI.Services;

/// <summary>
/// Watches real Windows Desktop folders (%USERPROFILE%\Desktop & Public Desktop),
/// extracts crisp icons / real image thumbnails without shortcut arrows, persists drag positions,
/// and runs real file operations (open, rename, reveal in Explorer, move to Recycle Bin, new folder).
/// </summary>
internal sealed class DesktopItemsService : IDisposable
{
    public const string RecycleBinVirtualPath = "shell:RecycleBinFolder";

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif",
    };

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly Dispatcher _dispatcher;
    private readonly IconExtractor _iconExtractor;
    private readonly string _userDesktopDir;
    private readonly string _publicDesktopDir;
    private readonly string _layoutPath;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly DispatcherTimer _debounceTimer;
    private readonly ConcurrentDictionary<string, string?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, DesktopGridPosDto> _positions = new(StringComparer.OrdinalIgnoreCase);
    private List<DesktopItemDto> _items = new();
    private string _sortBy = "manual"; // "manual" | "name" | "kind" | "date"
    private int _gridMaxCols = 16;
    private int _gridMaxRows = 7;
    private bool _disposed;

    public event Action? ItemsChanged;
    public IReadOnlyList<DesktopItemDto> CurrentItems => _items;

    public DesktopItemsService(Dispatcher dispatcher, IconExtractor iconExtractor)
    {
        _dispatcher = dispatcher;
        _iconExtractor = iconExtractor;

        _userDesktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        _publicDesktopDir = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        string dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "sertachUI");
        Directory.CreateDirectory(dataDir);
        _layoutPath = Path.Combine(dataDir, "desktop-layout.json");

        InitializeDefaultGridMetrics();
        LoadPositions();

        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(220),
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            RefreshNow();
        };
    }

    public void Start()
    {
        WatchDirectory(_userDesktopDir);
        if (!string.IsNullOrWhiteSpace(_publicDesktopDir)
            && !string.Equals(_publicDesktopDir, _userDesktopDir, StringComparison.OrdinalIgnoreCase))
        {
            WatchDirectory(_publicDesktopDir);
        }

        RefreshNow();
    }

    private void WatchDirectory(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
        try
        {
            var watcher = new FileSystemWatcher(dir)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                EnableRaisingEvents = true,
            };
            FileSystemEventHandler onAny = (_, _) => ScheduleRefresh();
            RenamedEventHandler onRename = (_, _) => ScheduleRefresh();
            watcher.Created += onAny;
            watcher.Deleted += onAny;
            watcher.Changed += onAny;
            watcher.Renamed += onRename;
            _watchers.Add(watcher);
        }
        catch
        {
            // Ignore watcher access issues
        }
    }

    private void ScheduleRefresh()
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _debounceTimer.Stop();
            _debounceTimer.Start();
        });
    }

    public void RefreshNow(bool clearIconCache = false)
    {
        if (_disposed) return;

        if (clearIconCache)
        {
            _iconCache.Clear();
        }

        var rawList = new List<DesktopItemDto>();
        ScanDirectory(_userDesktopDir, isPublic: false, rawList);
        if (!string.IsNullOrWhiteSpace(_publicDesktopDir)
            && !string.Equals(_publicDesktopDir, _userDesktopDir, StringComparison.OrdinalIgnoreCase))
        {
            ScanDirectory(_publicDesktopDir, isPublic: true, rawList);
        }

        // Default tidy order: Folders first, then Files/Shortcuts alphabetically
        rawList = _sortBy switch
        {
            "date" => rawList.OrderByDescending(i => i.ModifiedTicks).ToList(),
            "kind" => rawList.OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            _ => rawList
                .OrderBy(i => i.Kind == "folder" ? 0 : 1)
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
        };

        // Always include real Windows Recycle Bin (live empty/full icon + item count)
        var rbInfo = new Win32Native.SHQUERYRBINFO { cbSize = Marshal.SizeOf<Win32Native.SHQUERYRBINFO>() };
        Win32Native.SHQueryRecycleBin(null, ref rbInfo);
        rawList.Insert(0, new DesktopItemDto
        {
            Id = RecycleBinVirtualPath.ToLowerInvariant(),
            Path = RecycleBinVirtualPath,
            Name = Loc.T("system.recycleBin"),
            Extension = string.Empty,
            Kind = "recycle-bin",
            IsPublic = false,
            IconDataUrl = _iconExtractor.GetRecycleBinIconDataUrl(),
            ModifiedTicks = DateTime.MaxValue.Ticks,
        });

        var currentPaths = new HashSet<string>(rawList.Select(item => item.Path), StringComparer.OrdinalIgnoreCase);
        foreach (string cachedPath in _iconCache.Keys)
        {
            if (!currentPaths.Contains(cachedPath))
            {
                _iconCache.TryRemove(cachedPath, out _);
            }
        }

        // Assign deterministic, collision-free, persisted grid slots to EVERY item so no icon can ever drift or stack
        bool positionsChanged = AssignAndPersistGridPositions(rawList);
        if (positionsChanged)
        {
            SavePositions();
        }

        _items = rawList;
        ShellLogger.Info($"DesktopItemsService loaded {_items.Count} desktop items.");
        ItemsChanged?.Invoke();
    }

    private void InitializeDefaultGridMetrics()
    {
        try
        {
            var mon = MonitorService.GetTargetMonitor();
            double w = mon.DipWidth;
            double h = Math.Max(200, mon.DipHeight - AppBarManager.TopBarDipHeight);
            _gridMaxCols = Math.Max(1, (int)Math.Floor((w - 36.0) / 92.0));
            _gridMaxRows = Math.Max(1, (int)Math.Floor((h - 90.0) / 98.0));
        }
        catch
        {
            _gridMaxCols = 16;
            _gridMaxRows = 7;
        }
    }

    public void UpdateGridMetrics(int maxCols, int maxRows)
    {
        int nextCols = Math.Clamp(maxCols, 1, 64);
        int nextRows = Math.Clamp(maxRows, 1, 32);
        if (nextCols == _gridMaxCols && nextRows == _gridMaxRows) return;

        _gridMaxCols = nextCols;
        _gridMaxRows = nextRows;

        if (_items.Count > 0 && AssignAndPersistGridPositions(_items))
        {
            SavePositions();
            ItemsChanged?.Invoke();
        }
    }

    private bool AssignAndPersistGridPositions(List<DesktopItemDto> items)
    {
        bool changed = false;
        int maxCols = Math.Max(1, _gridMaxCols);
        int maxRows = Math.Max(1, _gridMaxRows);

        var activePaths = new HashSet<string>(items.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        var staleKeys = _positions.Keys.Where(k => !activePaths.Contains(k)).ToList();
        foreach (string stale in staleKeys)
        {
            _positions.Remove(stale);
            changed = true;
        }

        var occupied = new HashSet<(int Col, int Row)>();
        var unplaced = new List<DesktopItemDto>();

        // 1. Honor existing saved positions first (clamped safely within visible grid, strictly collision-free)
        foreach (var item in items)
        {
            if (_positions.TryGetValue(item.Path, out var saved))
            {
                int c = Math.Clamp(saved.Col, 0, maxCols - 1);
                int r = Math.Clamp(saved.Row, 0, maxRows - 1);
                if (occupied.Add((c, r)))
                {
                    item.Col = c;
                    item.Row = r;
                    if (c != saved.Col || r != saved.Row)
                    {
                        _positions[item.Path] = new DesktopGridPosDto { Col = c, Row = r };
                        changed = true;
                    }
                    continue;
                }
            }
            unplaced.Add(item);
        }

        // 2. Place any new or colliding items in the nearest available slot (top-right column downward)
        foreach (var item in unplaced)
        {
            var slot = FindFirstFreeSlot(occupied, maxCols, maxRows);
            occupied.Add(slot);
            item.Col = slot.Col;
            item.Row = slot.Row;
            _positions[item.Path] = new DesktopGridPosDto { Col = slot.Col, Row = slot.Row };
            changed = true;
        }

        return changed;
    }

    private static (int Col, int Row) FindFirstFreeSlot(HashSet<(int Col, int Row)> occupied, int maxCols, int maxRows)
    {
        for (int c = 0; c < maxCols; c++)
        {
            for (int r = 0; r < maxRows; r++)
            {
                if (!occupied.Contains((c, r))) return (c, r);
            }
        }
        // Overflow fallback if desktop is 100% full
        return (maxCols - 1, maxRows - 1);
    }

    private static (int Col, int Row) FindNearestFreeSlot(
        int targetCol,
        int targetRow,
        HashSet<(int Col, int Row)> occupied,
        int maxCols,
        int maxRows)
    {
        int bestCol = Math.Clamp(targetCol, 0, maxCols - 1);
        int bestRow = Math.Clamp(targetRow, 0, maxRows - 1);
        if (!occupied.Contains((bestCol, bestRow))) return (bestCol, bestRow);

        int bestDistSq = int.MaxValue;
        for (int c = 0; c < maxCols; c++)
        {
            for (int r = 0; r < maxRows; r++)
            {
                if (occupied.Contains((c, r))) continue;
                int dc = c - bestCol;
                int dr = r - bestRow;
                int distSq = dc * dc + dr * dr;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestCol = c;
                    bestRow = r;
                }
            }
        }

        return (bestCol, bestRow);
    }

    private void ScanDirectory(string dir, bool isPublic, List<DesktopItemDto> target)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;

        try
        {
            foreach (string entryPath in Directory.EnumerateFileSystemEntries(dir))
            {
                try
                {
                    var attrs = File.GetAttributes(entryPath);
                    if ((attrs & FileAttributes.Hidden) != 0 || (attrs & FileAttributes.System) != 0) continue;

                    string fileName = Path.GetFileName(entryPath);
                    if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;

                    bool isDir = (attrs & FileAttributes.Directory) != 0;
                    string ext = isDir ? string.Empty : Path.GetExtension(entryPath);
                    bool isShortcut = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                        || ext.Equals(".url", StringComparison.OrdinalIgnoreCase);
                    bool isImage = !isDir && ImageExtensions.Contains(ext);

                    string displayName = isDir
                        ? fileName
                        : (isShortcut ? Path.GetFileNameWithoutExtension(fileName) : fileName);

                    string kind = isDir ? "folder" : isImage ? "image" : isShortcut ? "app" : "file";
                    // Use real native Windows Shell icons for folders, files, .lnk, and .url (Steam/Epic games),
                    // plus real image thumbnails for photos.
                    string? iconUrl = GetDesktopItemIconDataUrl(entryPath, isDir, isImage, isShortcut);

                    target.Add(new DesktopItemDto
                    {
                        Id = entryPath.ToLowerInvariant(),
                        Path = entryPath,
                        Name = displayName,
                        Extension = ext.ToLowerInvariant(),
                        Kind = kind,
                        IsPublic = isPublic,
                        IconDataUrl = iconUrl,
                        ModifiedTicks = Directory.GetLastWriteTimeUtc(entryPath).Ticks,
                    });
                }
                catch
                {
                    // Skip unreadable entry
                }
            }
        }
        catch
        {
            // Ignore directory enumeration failure
        }
    }

    private string? GetDesktopItemIconDataUrl(string path, bool isDir, bool isImage, bool isShortcut)
    {
        if (_iconCache.TryGetValue(path, out var cached)) return cached;

        string? result = null;

        // 1. Real photo thumbnail for image files
        if (isImage)
        {
            result = TryCreateImageThumbnail(path);
        }

        // 2. Real native Windows Shell icon for folders (respects Windows 11 yellow folders & custom desktop.ini icons!)
        if (result == null && isDir)
        {
            result = _iconExtractor.GetShellIconDataUrl(path);
        }

        // 3. Steam / Epic Games / web .url shortcuts (parse IconFile= from INI text so game icons work!)
        if (result == null && isShortcut && path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
        {
            string? urlIconPath = TryResolveUrlShortcutIconPath(path);
            if (!string.IsNullOrWhiteSpace(urlIconPath) && File.Exists(urlIconPath))
            {
                result = _iconExtractor.GetIconInfoForFile(urlIconPath).DataUrl
                    ?? _iconExtractor.GetShellIconDataUrl(urlIconPath);
            }
        }

        // 4. Classic .lnk shortcuts (resolved without the ugly Windows shortcut overlay arrow)
        if (result == null && isShortcut && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            string? resolved = TryResolveShortcutIconTarget(path);
            if (!string.IsNullOrWhiteSpace(resolved) && File.Exists(resolved))
            {
                result = _iconExtractor.GetIconInfoForFile(resolved).DataUrl
                    ?? _iconExtractor.GetShellIconDataUrl(resolved);
            }
        }

        // 5. Real native Windows Shell icon for all other files (PDF, DOCX, XLSX, ZIP, RAR, TXT, MP4, etc.)
        if (result == null)
        {
            result = _iconExtractor.GetShellIconDataUrl(path)
                ?? _iconExtractor.GetIconInfoForFile(path).DataUrl;
        }

        _iconCache[path] = result;
        return result;
    }

    private static string? TryResolveUrlShortcutIconPath(string urlFilePath)
    {
        try
        {
            foreach (string line in File.ReadLines(urlFilePath))
            {
                if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = line.Substring("IconFile=".Length).Trim().Trim('"');
                    if (File.Exists(val)) return val;
                }
            }
        }
        catch
        {
            // Ignore unreadable .url file
        }
        return null;
    }

    public void EmptyRecycleBin()
    {
        try
        {
            Win32Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0);
            RefreshNow();
        }
        catch
        {
            // Ignore cancel
        }
    }

    private static string? TryCreateImageThumbnail(string imagePath)
    {
        try
        {
            using var fs = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var img = Image.FromStream(fs);
            using var bmp = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.HighQuality;

                int side = Math.Min(img.Width, img.Height);
                int sx = (img.Width - side) / 2;
                int sy = (img.Height - side) / 2;
                g.DrawImage(img, new Rectangle(0, 0, 96, 96), new Rectangle(sx, sy, side, side), GraphicsUnit.Pixel);
            }

            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return $"data:image/png;base64,{Convert.ToBase64String(ms.ToArray())}";
        }
        catch
        {
            return null;
        }
    }

    private static string? TryResolveShortcutIconTarget(string lnkPath)
    {
        object? wsh = null;
        try
        {
            Type? t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return null;
            wsh = Activator.CreateInstance(t);
            if (wsh == null) return null;
            dynamic sc = ((dynamic)wsh).CreateShortcut(lnkPath);
            string iconLoc = sc.IconLocation ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(iconLoc))
            {
                string cleaned = iconLoc.Split(',')[0].Trim().Trim('"');
                if (File.Exists(cleaned)) return cleaned;
            }
            string target = sc.TargetPath ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(target) && File.Exists(target)) return target;
        }
        catch
        {
            // Ignore shortcut resolution error
        }
        finally
        {
            if (wsh != null && Marshal.IsComObject(wsh)) Marshal.ReleaseComObject(wsh);
        }
        return null;
    }

    public void OpenItem(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
        }
        catch
        {
            // Ignore launch error
        }
    }

    public void RevealInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true,
            });
        }
        catch
        {
            // Ignore
        }
    }

    public void RenameItem(string path, string newName)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(newName)) return;
        string cleanName = newName.Trim();
        if (cleanName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;

        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir)) return;

            bool isDir = Directory.Exists(path);
            string ext = isDir ? string.Empty : Path.GetExtension(path);
            if (!isDir && (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) || ext.Equals(".url", StringComparison.OrdinalIgnoreCase))
                && !cleanName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                cleanName += ext;
            }

            string dest = Path.Combine(dir, cleanName);
            if (string.Equals(path, dest, StringComparison.OrdinalIgnoreCase)) return;

            if (isDir) Directory.Move(path, dest);
            else File.Move(path, dest);

            if (_positions.TryGetValue(path, out var pos))
            {
                _positions.Remove(path);
                _positions[dest] = pos;
                SavePositions();
            }
            _iconCache.TryRemove(path, out _);
            RefreshNow();
        }
        catch
        {
            // Ignore permission/lock rename error
        }
    }

    public void MoveToRecycleBin(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (Directory.Exists(path))
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                    path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            else if (File.Exists(path))
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            _positions.Remove(path);
            SavePositions();
            RefreshNow();
        }
        catch
        {
            // Ignore user cancel or permission error
        }
    }

    public void CreateNewFolder()
    {
        try
        {
            string baseName = $"{Loc.T("desktop.new")} {Loc.T("desktop.folder")}";
            string target = Path.Combine(_userDesktopDir, baseName);
            int idx = 2;
            while (Directory.Exists(target))
            {
                target = Path.Combine(_userDesktopDir, $"{baseName} {idx++}");
            }
            Directory.CreateDirectory(target);
            RefreshNow();
        }
        catch
        {
            // Ignore
        }
    }

    /// <summary>
    /// Handles native OS files/folders dragged from File Explorer (or any app) onto the Desktop,
    /// onto a Desktop folder, or onto the Recycle Bin. Follows authentic Windows Explorer semantics:
    /// - Recycle Bin drop -> Send to Recycle Bin
    /// - Alt held OR dragging an .exe without Ctrl/Shift -> Create safe .lnk shortcut
    /// - Ctrl held or cross-drive drop -> Copy with native Windows progress/conflict UI
    /// - Same-drive drop or Shift held -> Move with native Windows progress/conflict UI
    /// Pre-registers exact drop grid cells so dropped files land right where the cursor released them.
    /// </summary>
    public void HandleExternalFileDrop(
        IReadOnlyList<string> sourcePaths,
        int targetCol,
        int targetRow,
        int? maxCols,
        int? maxRows,
        string? targetFolderPath,
        bool ctrlKey,
        bool shiftKey,
        bool altKey)
    {
        if (_disposed || sourcePaths.Count == 0) return;

        var validSources = sourcePaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (validSources.Count == 0) return;

        // 1. Dropped directly onto Recycle Bin
        if (string.Equals(targetFolderPath, RecycleBinVirtualPath, StringComparison.OrdinalIgnoreCase))
        {
            _ = Task.Run(() =>
            {
                foreach (string src in validSources)
                {
                    try
                    {
                        if (Directory.Exists(src))
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                                src,
                                Microsoft.VisualBasic.FileIO.UIOption.AllDialogs,
                                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
                                Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                        }
                        else if (File.Exists(src))
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                                src,
                                Microsoft.VisualBasic.FileIO.UIOption.AllDialogs,
                                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
                                Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                        }
                    }
                    catch (Exception ex)
                    {
                        ShellLogger.Error($"External drop recycle failed for '{src}'", ex);
                    }
                }
                _dispatcher.BeginInvoke(() => RefreshNow());
            });
            return;
        }

        // 2. Resolve destination directory (Desktop folder drop vs Desktop surface drop)
        bool dropToDesktopSurface = string.IsNullOrWhiteSpace(targetFolderPath) || !Directory.Exists(targetFolderPath);
        string destDir = dropToDesktopSurface ? _userDesktopDir : targetFolderPath!;
        string destRoot = Path.GetPathRoot(destDir) ?? string.Empty;

        if (maxCols.HasValue && maxCols.Value > 0) _gridMaxCols = Math.Clamp(maxCols.Value, 1, 64);
        if (maxRows.HasValue && maxRows.Value > 0) _gridMaxRows = Math.Clamp(maxRows.Value, 1, 32);

        // Pre-plan exact drop slots on the Desktop surface so files land right under the cursor
        var plannedPositions = new List<(string DestPath, int Col, int Row)>();
        var occupied = new HashSet<(int Col, int Row)>();
        if (dropToDesktopSurface)
        {
            foreach (var it in _items)
            {
                if (it.Col.HasValue && it.Row.HasValue) occupied.Add((it.Col.Value, it.Row.Value));
            }
        }

        var ops = new List<(string Src, string Dest, string Mode)>();
        var sameDesktopRepositions = new List<DesktopMoveEntryDto>();
        int cols = Math.Max(1, _gridMaxCols);
        int rows = Math.Max(1, _gridMaxRows);
        int clampedCol = Math.Clamp(targetCol, 0, cols - 1);
        int clampedRow = Math.Clamp(targetRow, 0, rows - 1);

        foreach (string src in validSources)
        {
            bool isDir = Directory.Exists(src);
            string? srcParent = Path.GetDirectoryName(src);

            // Prevent dropping a folder into itself or its own descendant
            if (isDir && (destDir.Equals(src, StringComparison.OrdinalIgnoreCase)
                || destDir.StartsWith(src.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string trimmedSrcParent = srcParent?.TrimEnd('\\') ?? string.Empty;
            string trimmedDestDir = destDir.TrimEnd('\\');
            bool sameDir = !string.IsNullOrWhiteSpace(trimmedSrcParent)
                && string.Equals(trimmedSrcParent, trimmedDestDir, StringComparison.OrdinalIgnoreCase);

            bool fromDesktop = !string.IsNullOrWhiteSpace(trimmedSrcParent)
                && (string.Equals(trimmedSrcParent, _userDesktopDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(_publicDesktopDir)
                        && string.Equals(trimmedSrcParent, _publicDesktopDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));

            // Authentic Windows Explorer operation selection:
            // - Alt held OR dragging an installed .exe from outside Desktop (without Shift/Ctrl) -> safe .lnk shortcut
            // - Ctrl held -> Copy
            // - Shift held -> Move
            // - Default -> same drive = Move, different drive = Copy
            bool isExe = !isDir && src.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            string mode;
            if (altKey || (isExe && !fromDesktop && !ctrlKey && !shiftKey))
            {
                mode = "link";
            }
            else if (ctrlKey)
            {
                mode = "copy";
            }
            else if (shiftKey)
            {
                mode = "move";
            }
            else
            {
                string srcRoot = Path.GetPathRoot(src) ?? string.Empty;
                mode = string.Equals(srcRoot, destRoot, StringComparison.OrdinalIgnoreCase) ? "move" : "copy";
            }

            if (sameDir && mode == "move")
            {
                // If user dragged a Desktop item out and dropped it back onto the Desktop surface, reposition its cell
                if (dropToDesktopSurface)
                {
                    sameDesktopRepositions.Add(new DesktopMoveEntryDto
                    {
                        Path = src,
                        Col = clampedCol,
                        Row = clampedRow,
                    });
                }
                continue;
            }

            string destPath;
            if (mode == "link")
            {
                string stem = isDir ? Path.GetFileName(src.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(src);
                if (string.IsNullOrWhiteSpace(stem)) stem = "Shortcut";
                destPath = Path.Combine(destDir, $"{stem}.lnk");
                int n = 2;
                while (File.Exists(destPath))
                {
                    destPath = Path.Combine(destDir, $"{stem} ({n++}).lnk");
                }
            }
            else
            {
                string leaf = Path.GetFileName(src.TrimEnd('\\'));
                destPath = Path.Combine(destDir, leaf);
                if (sameDir && mode == "copy")
                {
                    string stem = isDir ? leaf : Path.GetFileNameWithoutExtension(leaf);
                    string ext = isDir ? string.Empty : Path.GetExtension(leaf);
                    int n = 2;
                    while (File.Exists(destPath) || Directory.Exists(destPath))
                    {
                        destPath = Path.Combine(destDir, $"{stem} ({n++}){ext}");
                    }
                }
            }

            ops.Add((src, destPath, mode));

            if (dropToDesktopSurface)
            {
                var slot = FindNearestFreeSlot(clampedCol, clampedRow, occupied, cols, rows);
                occupied.Add(slot);
                plannedPositions.Add((destPath, slot.Col, slot.Row));
            }
        }

        if (sameDesktopRepositions.Count > 0)
        {
            UpdatePositionsBatch(sameDesktopRepositions, maxCols, maxRows);
        }

        if (ops.Count == 0) return;

        if (plannedPositions.Count > 0)
        {
            foreach (var p in plannedPositions)
            {
                _positions[p.DestPath] = new DesktopGridPosDto { Col = p.Col, Row = p.Row };
            }
            SavePositions();
        }

        ShellLogger.Info($"DesktopItemsService: file drop ({ops.Count} items) -> '{destDir}' (first mode={ops[0].Mode})");

        _ = Task.Run(() =>
        {
            foreach (var (src, dest, mode) in ops)
            {
                try
                {
                    if (mode == "link")
                    {
                        CreateWindowsShortcut(src, dest);
                    }
                    else if (Directory.Exists(src))
                    {
                        if (mode == "move")
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.MoveDirectory(
                                src,
                                dest,
                                Microsoft.VisualBasic.FileIO.UIOption.AllDialogs,
                                Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                        }
                        else
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.CopyDirectory(
                                src,
                                dest,
                                Microsoft.VisualBasic.FileIO.UIOption.AllDialogs,
                                Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                        }
                    }
                    else if (File.Exists(src))
                    {
                        if (mode == "move")
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.MoveFile(
                                src,
                                dest,
                                Microsoft.VisualBasic.FileIO.UIOption.AllDialogs,
                                Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                        }
                        else
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.CopyFile(
                                src,
                                dest,
                                Microsoft.VisualBasic.FileIO.UIOption.AllDialogs,
                                Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                        }
                    }
                }
                catch (Exception ex)
                {
                    ShellLogger.Error($"External drop '{mode}' failed for '{src}' -> '{dest}'", ex);
                }
            }

            _dispatcher.BeginInvoke(() => RefreshNow());
        });
    }

    private static void CreateWindowsShortcut(string targetPath, string shortcutPath)
    {
        Type? wshType = Type.GetTypeFromProgID("WScript.Shell");
        object? wsh = wshType != null ? Activator.CreateInstance(wshType) : null;
        if (wsh == null) return;
        try
        {
            dynamic sc = ((dynamic)wsh).CreateShortcut(shortcutPath);
            sc.TargetPath = targetPath;
            string? workDir = Directory.Exists(targetPath) ? targetPath : Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(workDir))
            {
                sc.WorkingDirectory = workDir;
            }
            sc.Save();
        }
        finally
        {
            if (Marshal.IsComObject(wsh)) Marshal.ReleaseComObject(wsh);
        }
    }

    public void UpdatePosition(string path, int col, int row, int? maxCols = null, int? maxRows = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        UpdatePositionsBatch(new List<DesktopMoveEntryDto>
        {
            new() { Path = path, Col = col, Row = row },
        }, maxCols, maxRows);
    }

    /// <summary>
    /// Atomically moves 1 or more desktop icons in memory (zero filesystem rescan!) with clean
    /// collision-free 1-to-1 swap when dropping onto an occupied cell.
    /// </summary>
    public void UpdatePositionsBatch(List<DesktopMoveEntryDto> moves, int? maxCols = null, int? maxRows = null)
    {
        if (moves == null || moves.Count == 0 || _items.Count == 0) return;

        if (maxCols.HasValue && maxCols.Value > 0) _gridMaxCols = Math.Clamp(maxCols.Value, 1, 64);
        if (maxRows.HasValue && maxRows.Value > 0) _gridMaxRows = Math.Clamp(maxRows.Value, 1, 32);

        int cols = Math.Max(1, _gridMaxCols);
        int rows = Math.Max(1, _gridMaxRows);

        // Ensure every item has an up-to-date locked position first
        AssignAndPersistGridPositions(_items);

        var byPath = new Dictionary<string, DesktopItemDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in _items) byPath[it.Path] = it;

        // Filter valid moves and record origin slots before moving
        var validMoves = new List<(DesktopItemDto Item, int FromCol, int FromRow, int ToCol, int ToRow)>();
        var movingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in moves)
        {
            if (string.IsNullOrWhiteSpace(m.Path) || !byPath.TryGetValue(m.Path, out var item)) continue;
            if (!movingPaths.Add(item.Path)) continue;

            int fromC = item.Col ?? 0;
            int fromR = item.Row ?? 0;
            int toC = Math.Clamp(m.Col, 0, cols - 1);
            int toR = Math.Clamp(m.Row, 0, rows - 1);
            validMoves.Add((item, fromC, fromR, toC, toR));
        }

        if (validMoves.Count == 0) return;

        // Track non-moving items' occupied slots
        var occupiedByStatic = new Dictionary<(int Col, int Row), DesktopItemDto>();
        foreach (var item in _items)
        {
            if (movingPaths.Contains(item.Path)) continue;
            var key = (item.Col ?? 0, item.Row ?? 0);
            occupiedByStatic[key] = item;
        }

        var finalOccupied = new HashSet<(int Col, int Row)>(occupiedByStatic.Keys);
        var displacedStatic = new List<(DesktopItemDto Item, int PreferredCol, int PreferredRow)>();

        // 1. Place all moving items at their exact requested slots (deduped)
        var placedMoving = new HashSet<(int Col, int Row)>();
        foreach (var mv in validMoves)
        {
            int targetC = mv.ToCol;
            int targetR = mv.ToRow;

            // If another item in the SAME batch already claimed this exact cell, nudge to nearest free
            if (placedMoving.Contains((targetC, targetR)))
            {
                var alt = FindNearestFreeSlot(targetC, targetR, placedMoving, cols, rows);
                targetC = alt.Col;
                targetR = alt.Row;
            }

            // If a non-moving item is sitting in the target slot, schedule clean 1-to-1 swap into the vacated origin slot!
            if (occupiedByStatic.TryGetValue((targetC, targetR), out var occupant))
            {
                occupiedByStatic.Remove((targetC, targetR));
                finalOccupied.Remove((targetC, targetR));
                displacedStatic.Add((occupant, mv.FromCol, mv.FromRow));
            }

            placedMoving.Add((targetC, targetR));
            finalOccupied.Add((targetC, targetR));

            mv.Item.Col = targetC;
            mv.Item.Row = targetR;
            _positions[mv.Item.Path] = new DesktopGridPosDto { Col = targetC, Row = targetR };
        }

        // 2. Relocate any swapped/displaced static item cleanly into the vacated origin slot (or nearest free slot)
        foreach (var disp in displacedStatic)
        {
            var dest = FindNearestFreeSlot(disp.PreferredCol, disp.PreferredRow, finalOccupied, cols, rows);
            finalOccupied.Add(dest);
            disp.Item.Col = dest.Col;
            disp.Item.Row = dest.Row;
            _positions[disp.Item.Path] = new DesktopGridPosDto { Col = dest.Col, Row = dest.Row };
        }

        SavePositions();
        ItemsChanged?.Invoke();
    }

    public void SortDesktop(string sortBy)
    {
        _sortBy = sortBy;
        _positions.Clear();
        RefreshNow();
    }

    public void ResetLayout()
    {
        _sortBy = "manual";
        _positions.Clear();
        try
        {
            if (File.Exists(_layoutPath))
            {
                File.Delete(_layoutPath);
            }
        }
        catch
        {
            // Ignore file lock error
        }
        RefreshNow();
    }

    private void LoadPositions()
    {
        if (!File.Exists(_layoutPath)) return;
        try
        {
            _positions = JsonSerializer.Deserialize<Dictionary<string, DesktopGridPosDto>>(File.ReadAllText(_layoutPath))
                ?? new(StringComparer.OrdinalIgnoreCase);
            _positions = new Dictionary<string, DesktopGridPosDto>(_positions, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            _positions = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SavePositions()
    {
        try
        {
            string tmpPath = _layoutPath + ".tmp";
            File.WriteAllText(tmpPath, JsonSerializer.Serialize(_positions, JsonOpts));
            File.Move(tmpPath, _layoutPath, overwrite: true);
        }
        catch
        {
            // Ignore transient IO error
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceTimer.Stop();
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
    }
}
