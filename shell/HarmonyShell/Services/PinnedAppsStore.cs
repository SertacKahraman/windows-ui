using System.Diagnostics;
using System.IO;
using System.Text.Json;
using HarmonyShell.Models;

namespace HarmonyShell.Services;

/// <summary>
/// Persists user pinned dock apps and HarmonyShell settings under %APPDATA%\HarmonyShell.
/// On first launch, imports existing Windows pinned taskbar shortcuts automatically.
/// </summary>
internal sealed class PinnedAppsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
    };

    private readonly string _dataDir;
    private readonly string _pinnedPath;
    private readonly string _settingsPath;

    public string DataDirectory => _dataDir;
    public List<PinnedAppRecord> PinnedApps { get; private set; } = new();
    public ShellSettingsDto Settings { get; private set; } = new();

    public PinnedAppsStore()
    {
        _dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HarmonyShell");
        _pinnedPath = Path.Combine(_dataDir, "pinned.json");
        _settingsPath = Path.Combine(_dataDir, "settings.json");

        Directory.CreateDirectory(_dataDir);
        Load();
    }

    private void Load()
    {
        if (File.Exists(_settingsPath))
        {
            try
            {
                Settings = JsonSerializer.Deserialize<ShellSettingsDto>(File.ReadAllText(_settingsPath)) ?? new ShellSettingsDto();
            }
            catch
            {
                Settings = new ShellSettingsDto();
            }
        }

        if (File.Exists(_pinnedPath))
        {
            try
            {
                PinnedApps = JsonSerializer.Deserialize<List<PinnedAppRecord>>(File.ReadAllText(_pinnedPath)) ?? new();
                return;
            }
            catch
            {
                PinnedApps = new();
            }
        }

        // First run: import existing Windows Taskbar pinned shortcuts
        PinnedApps = ImportWindowsPinnedTaskbarApps();
        if (PinnedApps.Count == 0)
        {
            PinnedApps.Add(new PinnedAppRecord
            {
                Id = NormalizeId(@"C:\Windows\explorer.exe"),
                Name = Loc.T("system.fileExplorer"),
                ExecutablePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            });
        }
        SavePinned();
    }

    public void SavePinned()
    {
        WriteJsonAtomic(_pinnedPath, JsonSerializer.Serialize(PinnedApps, JsonOpts));
    }

    public void SaveSettings()
    {
        WriteJsonAtomic(_settingsPath, JsonSerializer.Serialize(Settings, JsonOpts));
    }

    private static void WriteJsonAtomic(string targetPath, string content)
    {
        try
        {
            string tmpPath = targetPath + ".tmp";
            File.WriteAllText(tmpPath, content);
            File.Move(tmpPath, targetPath, overwrite: true);
        }
        catch
        {
            // Ignore write lock error
        }
    }

    public bool IsPinned(string id, string? exePath)
    {
        return PinnedApps.Any(p =>
            string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(exePath)
                && string.Equals(p.ExecutablePath, exePath, StringComparison.OrdinalIgnoreCase)));
    }

    public bool TogglePin(string id, string name, string? exePath)
    {
        var existing = PinnedApps.FirstOrDefault(p =>
            string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(exePath)
                && string.Equals(p.ExecutablePath, exePath, StringComparison.OrdinalIgnoreCase)));

        if (existing != null)
        {
            PinnedApps.Remove(existing);
            SavePinned();
            return false;
        }

        if (string.IsNullOrWhiteSpace(exePath)) return false;

        PinnedApps.Add(new PinnedAppRecord
        {
            Id = NormalizeId(exePath),
            Name = name,
            ExecutablePath = exePath,
        });
        SavePinned();
        return true;
    }

    public bool ReorderPinned(IReadOnlyList<string> orderedIds)
    {
        if (orderedIds.Count == 0 || PinnedApps.Count <= 1) return false;

        var byId = new Dictionary<string, PinnedAppRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var rec in PinnedApps)
        {
            byId.TryAdd(rec.Id, rec);
        }

        var next = new List<PinnedAppRecord>(PinnedApps.Count);
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawId in orderedIds)
        {
            if (byId.TryGetValue(rawId, out var rec) && added.Add(rec.Id))
            {
                next.Add(rec);
            }
        }

        // Preserve any records not present in orderedIds safely
        foreach (var rec in PinnedApps)
        {
            if (added.Add(rec.Id))
            {
                next.Add(rec);
            }
        }

        bool changed = next.Count == PinnedApps.Count
            && !next.Select(p => p.Id).SequenceEqual(PinnedApps.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
        if (!changed) return false;

        PinnedApps = next;
        SavePinned();
        return true;
    }

    public bool PinAppAt(
        string id,
        string name,
        string? exePath,
        int targetIndex,
        string? arguments = null,
        string? workingDir = null,
        string? iconPath = null)
    {
        var existing = PinnedApps.FirstOrDefault(p =>
            string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(exePath)
                && string.Equals(p.ExecutablePath, exePath, StringComparison.OrdinalIgnoreCase)));

        if (existing != null)
        {
            PinnedApps.Remove(existing);
            int clamped = Math.Clamp(targetIndex, 0, PinnedApps.Count);
            PinnedApps.Insert(clamped, existing);
            SavePinned();
            return true;
        }

        if (string.IsNullOrWhiteSpace(exePath)) return false;

        var record = new PinnedAppRecord
        {
            Id = NormalizeId(exePath),
            Name = name,
            ExecutablePath = exePath,
            Arguments = string.IsNullOrWhiteSpace(arguments) ? null : arguments,
            WorkingDirectory = string.IsNullOrWhiteSpace(workingDir) ? null : workingDir,
            IconPath = string.IsNullOrWhiteSpace(iconPath) ? null : iconPath,
        };
        int insertIdx = Math.Clamp(targetIndex, 0, PinnedApps.Count);
        PinnedApps.Insert(insertIdx, record);
        SavePinned();
        return true;
    }

    public bool CanPinFilePath(string? filePath)
    {
        return TryResolvePinnableTarget(filePath, out _, out _, out _, out _, out _);
    }

    public bool IsFilePathPinned(string? filePath)
    {
        if (!TryResolvePinnableTarget(filePath, out string exePath, out _, out _, out _, out _))
        {
            return false;
        }
        return IsPinned(NormalizeId(exePath), exePath);
    }

    public bool TogglePinFromFilePath(string filePath)
    {
        if (!TryResolvePinnableTarget(
            filePath,
            out string exePath,
            out string displayName,
            out string? args,
            out string? workDir,
            out string? iconPath))
        {
            return false;
        }

        string id = NormalizeId(exePath);
        var existing = PinnedApps.FirstOrDefault(p =>
            string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.ExecutablePath, exePath, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            PinnedApps.Remove(existing);
            SavePinned();
            return false;
        }

        PinnedApps.Add(new PinnedAppRecord
        {
            Id = id,
            Name = displayName,
            ExecutablePath = exePath,
            Arguments = args,
            WorkingDirectory = workDir,
            IconPath = iconPath,
        });
        SavePinned();
        return true;
    }

    private static bool TryResolvePinnableTarget(
        string? filePath,
        out string exePath,
        out string displayName,
        out string? arguments,
        out string? workingDirectory,
        out string? iconPath)
    {
        exePath = string.Empty;
        displayName = string.Empty;
        arguments = null;
        workingDirectory = null;
        iconPath = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;

        string ext = Path.GetExtension(filePath);
        if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            exePath = filePath;
            displayName = ResolveFriendlyExeName(filePath);
            workingDirectory = Path.GetDirectoryName(filePath);
            return true;
        }

        if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        Type? wshType = Type.GetTypeFromProgID("WScript.Shell");
        object? wshShell = wshType != null ? Activator.CreateInstance(wshType) : null;
        if (wshShell == null) return false;

        try
        {
            dynamic sc = ((dynamic)wshShell).CreateShortcut(filePath);
            string target = (sc.TargetPath ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(target)
                || !File.Exists(target)
                || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string args = (sc.Arguments ?? string.Empty).Trim();
            string workDir = (sc.WorkingDirectory ?? string.Empty).Trim();
            string iconLoc = (sc.IconLocation ?? string.Empty).Trim();

            exePath = target;
            displayName = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(displayName)) displayName = ResolveFriendlyExeName(target);
            arguments = string.IsNullOrWhiteSpace(args) ? null : args;
            workingDirectory = string.IsNullOrWhiteSpace(workDir) ? Path.GetDirectoryName(target) : workDir;
            if (!string.IsNullOrWhiteSpace(iconLoc))
            {
                string cleanedIcon = iconLoc.Split(',')[0].Trim().Trim('"');
                if (File.Exists(cleanedIcon)) iconPath = cleanedIcon;
            }
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (System.Runtime.InteropServices.Marshal.IsComObject(wshShell))
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(wshShell);
            }
        }
    }

    private static string ResolveFriendlyExeName(string exePath)
    {
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(exePath);
            if (!string.IsNullOrWhiteSpace(vi.FileDescription) && vi.FileDescription.Length <= 32)
            {
                return vi.FileDescription.Trim();
            }
            if (!string.IsNullOrWhiteSpace(vi.ProductName) && vi.ProductName.Length <= 32)
            {
                return vi.ProductName.Trim();
            }
        }
        catch
        {
            // Ignore version metadata failure
        }
        return Path.GetFileNameWithoutExtension(exePath);
    }

    public static string NormalizeId(string key)
    {
        return key.Trim().ToLowerInvariant();
    }

    private static List<PinnedAppRecord> ImportWindowsPinnedTaskbarApps()
    {
        var results = new List<PinnedAppRecord>();
        string pinnedDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

        if (!Directory.Exists(pinnedDir)) return results;

        Type? wshType = Type.GetTypeFromProgID("WScript.Shell");
        object? wshShell = wshType != null ? Activator.CreateInstance(wshType) : null;

        try
        {
            // Always ensure File Explorer is first just like Windows/HarmonyOS PC
            string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (File.Exists(explorerExe))
            {
                results.Add(new PinnedAppRecord
                {
                    Id = NormalizeId(explorerExe),
                    Name = Loc.T("system.fileExplorer"),
                    ExecutablePath = explorerExe,
                });
            }

            foreach (string lnk in Directory.EnumerateFiles(pinnedDir, "*.lnk"))
            {
                try
                {
                    if (wshShell == null) continue;
                    dynamic shortcut = ((dynamic)wshShell).CreateShortcut(lnk);
                    string target = shortcut.TargetPath ?? string.Empty;
                    string args = shortcut.Arguments ?? string.Empty;
                    string workDir = shortcut.WorkingDirectory ?? string.Empty;
                    string iconLocation = shortcut.IconLocation ?? string.Empty;

                    if (string.IsNullOrWhiteSpace(target) || !File.Exists(target)) continue;

                    string id = NormalizeId(target);
                    if (results.Any(r => r.Id == id)) continue;

                    string displayName = Path.GetFileNameWithoutExtension(lnk);
                    string? iconPath = null;
                    if (!string.IsNullOrWhiteSpace(iconLocation))
                    {
                        string cleaned = iconLocation.Split(',')[0].Trim().Trim('"');
                        if (File.Exists(cleaned)) iconPath = cleaned;
                    }

                    results.Add(new PinnedAppRecord
                    {
                        Id = id,
                        Name = displayName,
                        ExecutablePath = target,
                        Arguments = string.IsNullOrWhiteSpace(args) ? null : args,
                        WorkingDirectory = string.IsNullOrWhiteSpace(workDir) ? null : workDir,
                        IconPath = iconPath,
                    });
                }
                catch
                {
                    // Skip unreadable shortcut
                }
            }
        }
        finally
        {
            if (wshShell != null && System.Runtime.InteropServices.Marshal.IsComObject(wshShell))
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(wshShell);
            }
        }

        return results;
    }
}
