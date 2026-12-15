using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HarmonyShell.Models;
using HarmonyShell.Native;

namespace HarmonyShell.Services;

/// <summary>
/// Extracts authentic Windows Shell right-click context menus (IContextMenu / IContextMenu2 / IContextMenu3)
/// into structured DTO trees (with real icons, verbs, shortcuts, and lazy cascading submenus) so HarmonyShell
/// renders them inside its custom Windows 11 Acrylic UI and executes the real Windows Shell command on click.
/// </summary>
internal sealed class ShellContextMenuService : IDisposable
{
    private const uint CMF_NORMAL = 0x00000000;
    private const uint CMF_EXPLORE = 0x00000004;
    private const uint CMF_CANRENAME = 0x00000010;
    private const uint CMF_EXTENDEDVERBS = 0x00000100;

    private const uint MIIM_STATE = 0x00000001;
    private const uint MIIM_ID = 0x00000002;
    private const uint MIIM_SUBMENU = 0x00000004;
    private const uint MIIM_STRING = 0x00000040;
    private const uint MIIM_BITMAP = 0x00000080;
    private const uint MIIM_FTYPE = 0x00000100;

    private const uint MFT_SEPARATOR = 0x00000800;
    private const uint MF_BYPOSITION = 0x00000400;
    private const uint MFS_GRAYED = 0x00000003;
    private const uint MFS_CHECKED = 0x00000008;
    private const uint MFS_DEFAULT = 0x00001000;

    private const uint WM_INITMENUPOPUP = 0x0117;

    private const uint CMIC_MASK_UNICODE = 0x00004000;
    private const uint CMIC_MASK_PTINVOKE = 0x20000000;
    private const uint GCS_VERBA = 0x00000000;
    private const uint GCS_VERBW = 0x00000004;

    // Explorer DefView-equivalent commands above QueryContextMenu's [1..0x7FFF] ID space
    private const int CMD_VIEW_TOGGLE_ICONS = 0x8001;
    private const int CMD_VIEW_TOGGLE_WIDGETS = 0x8002;
    private const int CMD_SORT_NAME = 0x8003;
    private const int CMD_SORT_KIND = 0x8004;
    private const int CMD_SORT_DATE = 0x8005;
    private const int CMD_REFRESH = 0x8006;
    private const int CMD_VIEW_TOGGLE_INVERTED = 0x8007;
    private const int CMD_OPEN_WIDGET_GALLERY = 0x8008;
    private const int CMD_ITEM_TOGGLE_DOCK_PIN = 0x8010;

    private static readonly Guid IID_IShellFolder = new("000214E6-0000-0000-C000-000000000046");
    private static readonly Guid IID_IContextMenu = new("000214E4-0000-0000-C000-000000000046");

    private sealed class HiddenHostWindow : NativeWindow, IDisposable
    {
        public HiddenHostWindow()
        {
            CreateHandle(new CreateParams
            {
                Caption = "HarmonyShellContextMenuHost",
                Style = unchecked((int)0x80000000), // WS_POPUP
                ExStyle = Win32Native.WS_EX_TOOLWINDOW,
                X = 0,
                Y = 0,
                Width = 0,
                Height = 0,
            });
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }

    private sealed class SubmenuSlot
    {
        public IntPtr HSubMenu { get; init; }
        public int Position { get; init; }
        public bool Initialized { get; set; }
        public List<ShellMenuItemDto>? CachedItems { get; set; }
    }

    private sealed class ActiveMenuSession : IDisposable
    {
        public int SessionId { get; init; }
        public string? ItemPath { get; init; }
        public string? WorkingDirectory { get; init; }
        public Win32Native.POINT ScreenPoint { get; init; }
        public IntPtr Pidl { get; init; }
        public IntPtr HMenu { get; init; }
        public IShellFolder? Folder { get; init; }
        public IContextMenu? ContextMenu { get; init; }
        public IContextMenu2? ContextMenu2 { get; init; }
        public IContextMenu3? ContextMenu3 { get; init; }
        public Dictionary<string, SubmenuSlot> Submenus { get; } = new();
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (HMenu != IntPtr.Zero) DestroyMenu(HMenu);
            ReleaseCom(ContextMenu);
            ReleaseCom(Folder);
            if (Pidl != IntPtr.Zero) Win32Native.CoTaskMemFree(Pidl);
        }
    }

    private readonly Dispatcher _dispatcher;
    private readonly HiddenHostWindow _hostWindow = new();
    private readonly List<ActiveMenuSession> _retiringSessions = new();
    private ActiveMenuSession? _activeSession;
    private int _nextSessionId;
    private bool _disposed;

    public event Action<string>? RenameVerbRequested;
    public event Action<string>? BackgroundActionRequested;
    public event Action<string>? ToggleDockPinRequested;
    public event Action? CommandInvoked;

    public ShellContextMenuService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public ShellMenuSessionDto? BuildMenuForDesktopItem(
        string path,
        double clientX,
        double clientY,
        bool canPinToDock = false,
        bool isPinnedToDock = false)
    {
        if (_disposed || string.IsNullOrWhiteSpace(path)) return null;

        DisposeActiveSession();

        IntPtr pidl = IntPtr.Zero;
        IntPtr hMenu = IntPtr.Zero;
        IShellFolder? parentFolder = null;
        IContextMenu? ctxMenu = null;

        try
        {
            bool isRecycleBin = string.Equals(path, DesktopItemsService.RecycleBinVirtualPath, StringComparison.OrdinalIgnoreCase);
            if (isRecycleBin)
            {
                Guid rfid = Win32Native.FOLDERID_RecycleBinFolder;
                if (SHGetKnownFolderIDList(ref rfid, 0, IntPtr.Zero, out pidl) != 0 || pidl == IntPtr.Zero) return null;
            }
            else
            {
                if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return null;
            }

            Guid sfIid = IID_IShellFolder;
            if (SHBindToParent(pidl, ref sfIid, out object parentObj, out IntPtr childPidl) != 0) return null;
            parentFolder = parentObj as IShellFolder;
            if (parentFolder == null) return null;

            Guid cmIid = IID_IContextMenu;
            IntPtr[] apidl = { childPidl };
            if (parentFolder.GetUIObjectOf(_hostWindow.Handle, 1, apidl, ref cmIid, IntPtr.Zero, out object cmObj) != 0) return null;
            ctxMenu = cmObj as IContextMenu;
            if (ctxMenu == null) return null;

            hMenu = CreatePopupMenu();
            if (hMenu == IntPtr.Zero) return null;

            uint flags = CMF_NORMAL | CMF_EXPLORE;
            if (!isRecycleBin) flags |= CMF_CANRENAME;
            if ((Control.ModifierKeys & Keys.Shift) != 0) flags |= CMF_EXTENDEDVERBS;

            int hr = ctxMenu.QueryContextMenu(hMenu, 0, 1, 0x7FFF, flags);
            if (hr < 0) return null;

            Win32Native.GetCursorPos(out var screenPt);
            string? workingDir = isRecycleBin
                ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                : Path.GetDirectoryName(path);

            var session = new ActiveMenuSession
            {
                SessionId = ++_nextSessionId,
                ItemPath = path,
                WorkingDirectory = workingDir,
                ScreenPoint = screenPt,
                Pidl = pidl,
                HMenu = hMenu,
                Folder = parentFolder,
                ContextMenu = ctxMenu,
                ContextMenu2 = ctxMenu as IContextMenu2,
                ContextMenu3 = ctxMenu as IContextMenu3,
            };

            // Ownership transferred to session
            pidl = IntPtr.Zero;
            hMenu = IntPtr.Zero;
            parentFolder = null;
            ctxMenu = null;

            var items = ExtractMenuItems(session.HMenu, session);
            if (!isRecycleBin && canPinToDock)
            {
                int insertAt = items.Count > 0 && items[0].Kind == "item" ? 1 : 0;
                items.Insert(insertAt, new ShellMenuItemDto
                {
                    Id = CMD_ITEM_TOGGLE_DOCK_PIN,
                    Label = isPinnedToDock ? Loc.T("dock.unpin") : Loc.T("dock.pin"),
                    Kind = "item",
                    Verb = "pin-dock",
                });
            }
            _activeSession = session;

            string title = isRecycleBin
                ? Loc.T("system.recycleBin")
                : Path.GetFileName(path);

            return new ShellMenuSessionDto
            {
                SessionId = session.SessionId,
                X = clientX,
                Y = clientY,
                Title = title,
                Items = items,
            };
        }
        catch (Exception ex)
        {
            ShellLogger.Error($"BuildMenuForDesktopItem failed for '{path}'", ex);
            return null;
        }
        finally
        {
            if (hMenu != IntPtr.Zero) DestroyMenu(hMenu);
            ReleaseCom(ctxMenu);
            ReleaseCom(parentFolder);
            if (pidl != IntPtr.Zero) Win32Native.CoTaskMemFree(pidl);
        }
    }

    public ShellMenuSessionDto? BuildMenuForDesktopBackground(
        bool showDesktopIcons,
        bool showDesktopWidgets,
        bool invertedLayout,
        double clientX,
        double clientY)
    {
        if (_disposed) return null;

        DisposeActiveSession();

        IntPtr hMenu = IntPtr.Zero;
        IShellFolder? rootDesktop = null;
        IContextMenu? ctxMenu = null;

        try
        {
            if (SHGetDesktopFolder(out rootDesktop) != 0 || rootDesktop == null) return null;

            Guid cmIid = IID_IContextMenu;
            if (rootDesktop.CreateViewObject(_hostWindow.Handle, ref cmIid, out object cmObj) != 0) return null;
            ctxMenu = cmObj as IContextMenu;
            if (ctxMenu == null) return null;

            hMenu = CreatePopupMenu();
            if (hMenu == IntPtr.Zero) return null;

            uint flags = CMF_NORMAL | CMF_EXPLORE;
            if ((Control.ModifierKeys & Keys.Shift) != 0) flags |= CMF_EXTENDEDVERBS;

            int hr = ctxMenu.QueryContextMenu(hMenu, 0, 1, 0x7FFF, flags);
            if (hr < 0) return null;

            Win32Native.GetCursorPos(out var screenPt);
            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            var session = new ActiveMenuSession
            {
                SessionId = ++_nextSessionId,
                ItemPath = null,
                WorkingDirectory = desktopDir,
                ScreenPoint = screenPt,
                Pidl = IntPtr.Zero,
                HMenu = hMenu,
                Folder = rootDesktop,
                ContextMenu = ctxMenu,
                ContextMenu2 = ctxMenu as IContextMenu2,
                ContextMenu3 = ctxMenu as IContextMenu3,
            };

            // Ownership transferred to session
            hMenu = IntPtr.Zero;
            rootDesktop = null;
            ctxMenu = null;

            var items = BuildDesktopDefViewPrefix(showDesktopIcons, showDesktopWidgets, invertedLayout);
            var shellItems = ExtractMenuItems(session.HMenu, session);
            if (shellItems.Count > 0)
            {
                items.Add(new ShellMenuItemDto { Kind = "separator" });
                items.AddRange(shellItems);
            }

            _activeSession = session;

            return new ShellMenuSessionDto
            {
                SessionId = session.SessionId,
                X = clientX,
                Y = clientY,
                Title = null,
                Items = items,
            };
        }
        catch (Exception ex)
        {
            ShellLogger.Error("BuildMenuForDesktopBackground failed", ex);
            return null;
        }
        finally
        {
            if (hMenu != IntPtr.Zero) DestroyMenu(hMenu);
            ReleaseCom(ctxMenu);
            ReleaseCom(rootDesktop);
        }
    }

    public List<ShellMenuItemDto> ExpandSubmenu(int sessionId, string submenuKey)
    {
        var session = _activeSession;
        if (_disposed || session == null || session.SessionId != sessionId) return new List<ShellMenuItemDto>();
        if (!session.Submenus.TryGetValue(submenuKey, out var slot)) return new List<ShellMenuItemDto>();

        if (slot.CachedItems != null) return slot.CachedItems;

        try
        {
            if (!slot.Initialized)
            {
                slot.Initialized = true;
                if (session.ContextMenu3 != null)
                {
                    session.ContextMenu3.HandleMenuMsg2(WM_INITMENUPOPUP, slot.HSubMenu, new IntPtr(slot.Position), out _);
                }
                else if (session.ContextMenu2 != null)
                {
                    session.ContextMenu2.HandleMenuMsg(WM_INITMENUPOPUP, slot.HSubMenu, new IntPtr(slot.Position));
                }
            }

            var items = ExtractMenuItems(slot.HSubMenu, session);
            slot.CachedItems = items;
            return items;
        }
        catch (Exception ex)
        {
            ShellLogger.Error($"ExpandSubmenu failed for '{submenuKey}'", ex);
            slot.CachedItems = new List<ShellMenuItemDto>();
            return slot.CachedItems;
        }
    }

    public void InvokeCommand(int sessionId, int cmdId)
    {
        var session = _activeSession;
        if (_disposed || session == null || session.SessionId != sessionId) return;

        // Detach active session immediately so user can open a new menu at any time
        _activeSession = null;

        // Handle HarmonyShell custom commands above QueryContextMenu's [1..0x7FFF] ID space
        if (cmdId >= CMD_VIEW_TOGGLE_ICONS)
        {
            string? itemPath = session.ItemPath;
            session.Dispose();
            switch (cmdId)
            {
                case CMD_VIEW_TOGGLE_ICONS: BackgroundActionRequested?.Invoke("toggleIcons"); break;
                case CMD_VIEW_TOGGLE_WIDGETS: BackgroundActionRequested?.Invoke("toggleWidgets"); break;
                case CMD_SORT_NAME: BackgroundActionRequested?.Invoke("sort:name"); break;
                case CMD_SORT_KIND: BackgroundActionRequested?.Invoke("sort:kind"); break;
                case CMD_SORT_DATE: BackgroundActionRequested?.Invoke("sort:date"); break;
                case CMD_REFRESH: BackgroundActionRequested?.Invoke("refresh"); break;
                case CMD_VIEW_TOGGLE_INVERTED: BackgroundActionRequested?.Invoke("toggleInverted"); break;
                case CMD_OPEN_WIDGET_GALLERY: BackgroundActionRequested?.Invoke("openWidgetGallery"); break;
                case CMD_ITEM_TOGGLE_DOCK_PIN:
                    if (!string.IsNullOrWhiteSpace(itemPath))
                    {
                        ToggleDockPinRequested?.Invoke(itemPath);
                    }
                    break;
            }
            return;
        }

        if (cmdId < 1 || cmdId > 0x7FFF || session.ContextMenu == null)
        {
            session.Dispose();
            return;
        }

        uint cmdOffset = (uint)(cmdId - 1);

        // Intercept "rename" verb on desktop items and hand off to our inline desktop rename box
        if (!string.IsNullOrEmpty(session.ItemPath))
        {
            string verb = TryGetCommandVerb(session.ContextMenu, cmdOffset);
            if (verb.Equals("rename", StringComparison.OrdinalIgnoreCase))
            {
                string renameTarget = session.ItemPath;
                session.Dispose();
                RenameVerbRequested?.Invoke(renameTarget);
                return;
            }
        }

        IntPtr dirAnsi = IntPtr.Zero;
        IntPtr dirUni = IntPtr.Zero;
        try
        {
            if (!string.IsNullOrWhiteSpace(session.WorkingDirectory))
            {
                dirAnsi = Marshal.StringToHGlobalAnsi(session.WorkingDirectory);
                dirUni = Marshal.StringToHGlobalUni(session.WorkingDirectory);
            }

            var invoke = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE,
                hwnd = _hostWindow.Handle,
                lpVerb = new IntPtr((int)cmdOffset),
                lpVerbW = new IntPtr((int)cmdOffset),
                lpDirectory = dirAnsi,
                lpDirectoryW = dirUni,
                nShow = Win32Native.SW_SHOWNORMAL,
                ptInvoke = session.ScreenPoint,
            };

            session.ContextMenu.InvokeCommand(ref invoke);
            CommandInvoked?.Invoke();
        }
        catch (Exception ex)
        {
            ShellLogger.Error($"InvokeCommand({cmdId}) failed", ex);
        }
        finally
        {
            if (dirAnsi != IntPtr.Zero) Marshal.FreeHGlobal(dirAnsi);
            if (dirUni != IntPtr.Zero) Marshal.FreeHGlobal(dirUni);
            RetireSessionDeferred(session);
        }
    }

    public void CloseSession(int sessionId)
    {
        if (_activeSession != null && _activeSession.SessionId == sessionId)
        {
            DisposeActiveSession();
        }
    }

    private void DisposeActiveSession()
    {
        if (_activeSession == null) return;
        var old = _activeSession;
        _activeSession = null;
        old.Dispose();
    }

    private void RetireSessionDeferred(ActiveMenuSession session)
    {
        _retiringSessions.Add(session);
        _ = _dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(1500);
            if (_retiringSessions.Remove(session))
            {
                session.Dispose();
            }
        });
    }

    private static List<ShellMenuItemDto> BuildDesktopDefViewPrefix(bool showIcons, bool showWidgets, bool invertedLayout)
    {
        return new List<ShellMenuItemDto>
        {
            new()
            {
                Id = 0,
                Label = Loc.T("desktop.view"),
                Kind = "submenu",
                Verb = "view",
                SubmenuKey = "defview:view",
                Children = new List<ShellMenuItemDto>
                {
                    new()
                    {
                        Id = CMD_VIEW_TOGGLE_ICONS,
                        Label = Loc.T("desktop.showIcons"),
                        Kind = "item",
                        Verb = "view-icons",
                        Checked = showIcons,
                    },
                    new()
                    {
                        Id = CMD_VIEW_TOGGLE_WIDGETS,
                        Label = Loc.T("desktop.showWidgets"),
                        Kind = "item",
                        Verb = "view-widgets",
                        Checked = showWidgets,
                    },
                    new() { Kind = "separator" },
                    new()
                    {
                        Id = CMD_VIEW_TOGGLE_INVERTED,
                        Label = Loc.T("desktop.invertedModeItem"),
                        Kind = "item",
                        Verb = "view",
                        Checked = invertedLayout,
                    },
                },
            },
            new()
            {
                Id = 0,
                Label = Loc.T("desktop.sortBy"),
                Kind = "submenu",
                Verb = "sort",
                SubmenuKey = "defview:sort",
                Children = new List<ShellMenuItemDto>
                {
                    new() { Id = CMD_SORT_NAME, Label = Loc.T("desktop.sortName"), Kind = "item", Verb = "sort" },
                    new() { Id = CMD_SORT_KIND, Label = Loc.T("desktop.sortKind"), Kind = "item", Verb = "sort" },
                    new() { Id = CMD_SORT_DATE, Label = Loc.T("desktop.sortDate"), Kind = "item", Verb = "sort" },
                },
            },
            new()
            {
                Id = CMD_OPEN_WIDGET_GALLERY,
                Label = Loc.T("desktop.widgetLibrary"),
                Kind = "item",
                Verb = "widget-library",
            },
            new()
            {
                Id = CMD_REFRESH,
                Label = Loc.T("desktop.refresh"),
                Kind = "item",
                Verb = "refresh",
            },
        };
    }

    private static string LocalizeCanonicalShellLabelIfNeeded(string nativeLabel, string? verb)
    {
        if (string.IsNullOrWhiteSpace(verb)) return nativeLabel;

        // Keep Windows's exact native wording when HarmonyShell's language matches Windows's OS display language
        string osTwoLetter = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        string activeTwoLetter = Loc.Culture.TwoLetterISOLanguageName;
        if (string.Equals(osTwoLetter, activeTwoLetter, StringComparison.OrdinalIgnoreCase))
        {
            return nativeLabel;
        }

        string? key = verb.ToLowerInvariant() switch
        {
            "open" => "common.open",
            "cut" => "desktop.cut",
            "copy" => "desktop.copy",
            "paste" => "desktop.paste",
            "pastelink" => "desktop.pasteShortcut",
            "rename" => "desktop.rename",
            "delete" => "desktop.delete",
            "properties" => "desktop.properties",
            "empty" => "desktop.emptyRecycleBin",
            "runas" => "desktop.runAsAdmin",
            "edit" => "desktop.edit",
            "link" => "desktop.createShortcut",
            _ => null,
        };

        return key != null ? Loc.T(key) : nativeLabel;
    }

    private static List<ShellMenuItemDto> ExtractMenuItems(IntPtr hMenu, ActiveMenuSession session)
    {
        var result = new List<ShellMenuItemDto>();
        int count = GetMenuItemCount(hMenu);
        if (count <= 0) return result;

        for (int i = 0; i < count; i++)
        {
            var mii = new MENUITEMINFOW
            {
                cbSize = (uint)Marshal.SizeOf<MENUITEMINFOW>(),
                fMask = MIIM_FTYPE | MIIM_STATE | MIIM_ID | MIIM_SUBMENU | MIIM_STRING | MIIM_BITMAP,
            };

            if (!GetMenuItemInfoW(hMenu, (uint)i, true, ref mii)) continue;

            if ((mii.fType & MFT_SEPARATOR) != 0)
            {
                if (result.Count > 0 && result[^1].Kind != "separator")
                {
                    result.Add(new ShellMenuItemDto { Kind = "separator" });
                }
                continue;
            }

            string rawText = string.Empty;
            if (mii.cch > 0 && mii.cch < 1024)
            {
                uint bufLen = mii.cch + 1;
                IntPtr strBuf = Marshal.AllocHGlobal((int)(bufLen * 2));
                try
                {
                    var textInfo = new MENUITEMINFOW
                    {
                        cbSize = (uint)Marshal.SizeOf<MENUITEMINFOW>(),
                        fMask = MIIM_STRING,
                        dwTypeData = strBuf,
                        cch = bufLen,
                    };
                    if (GetMenuItemInfoW(hMenu, (uint)i, true, ref textInfo))
                    {
                        rawText = Marshal.PtrToStringUni(strBuf) ?? string.Empty;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(strBuf);
                }
            }

            if (string.IsNullOrEmpty(rawText))
            {
                var sbFallback = new StringBuilder(256);
                if (GetMenuStringW(hMenu, (uint)i, sbFallback, sbFallback.Capacity, MF_BYPOSITION) > 0)
                {
                    rawText = sbFallback.ToString();
                }
            }

            var (label, shortcut) = CleanMenuLabel(rawText);
            bool hasSubmenu = mii.hSubMenu != IntPtr.Zero;

            string? verb = null;
            if (!hasSubmenu && mii.wID >= 1 && mii.wID <= 0x7FFF && session.ContextMenu != null)
            {
                verb = TryGetCommandVerb(session.ContextMenu, mii.wID - 1);
                if (string.IsNullOrEmpty(verb)) verb = null;
            }

            label = LocalizeCanonicalShellLabelIfNeeded(label, verb);

            if (string.IsNullOrWhiteSpace(label))
            {
                // Skip empty shell placeholder rows
                continue;
            }

            string? iconDataUrl = null;
            if (mii.hbmpItem.ToInt64() > 12)
            {
                iconDataUrl = ExtractBitmapAsPngDataUrl(mii.hbmpItem);
            }

            var dto = new ShellMenuItemDto
            {
                Id = hasSubmenu ? 0 : (int)mii.wID,
                Label = label,
                Shortcut = shortcut,
                Kind = hasSubmenu ? "submenu" : "item",
                Verb = verb,
                IconDataUrl = iconDataUrl,
                Checked = (mii.fState & MFS_CHECKED) != 0,
                Disabled = (mii.fState & MFS_GRAYED) != 0,
                IsDefault = (mii.fState & MFS_DEFAULT) != 0,
            };

            if (hasSubmenu)
            {
                string key = $"sub:{mii.hSubMenu.ToInt64():X}";
                dto.SubmenuKey = key;
                session.Submenus[key] = new SubmenuSlot
                {
                    HSubMenu = mii.hSubMenu,
                    Position = i,
                };
            }

            result.Add(dto);
        }

        // Trim any trailing separator
        while (result.Count > 0 && result[^1].Kind == "separator")
        {
            result.RemoveAt(result.Count - 1);
        }

        return result;
    }

    private static (string Label, string? Shortcut) CleanMenuLabel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (string.Empty, null);

        string text = raw;
        string? shortcut = null;
        int tabIndex = text.IndexOf('\t');
        if (tabIndex >= 0)
        {
            shortcut = text[(tabIndex + 1)..].Trim();
            if (string.IsNullOrEmpty(shortcut)) shortcut = null;
            text = text[..tabIndex];
        }

        // Convert Windows mnemonic "&" markers ("&&" -> literal "&", "&X" -> "X")
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '&')
            {
                if (i + 1 < text.Length && text[i + 1] == '&')
                {
                    sb.Append('&');
                    i++;
                }
                continue;
            }
            sb.Append(text[i]);
        }

        return (sb.ToString().Trim(), shortcut);
    }

    private static string? ExtractBitmapAsPngDataUrl(IntPtr hBitmap)
    {
        try
        {
            int bmpSize = Marshal.SizeOf<BITMAP>();
            if (GetObject(hBitmap, bmpSize, out BITMAP bmp) == 0) return null;
            int w = bmp.bmWidth;
            int h = Math.Abs(bmp.bmHeight);
            if (w <= 0 || h <= 0 || w > 64 || h > 64) return null;

            byte[] pixels = new byte[w * h * 4];
            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            };

            IntPtr hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return null;
            try
            {
                int lines = GetDIBits(hdc, hBitmap, 0, (uint)h, pixels, ref bi, 0);
                if (lines == 0) return null;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }

            bool hasAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                {
                    hasAlpha = true;
                    break;
                }
            }

            // Windows 10/11 shell menu bitmaps are 32-bit premultiplied BGRA (PARGB)
            var format = hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32;
            var source = BitmapSource.Create(w, h, 96, 96, format, null, pixels, w * 4);
            source.Freeze();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            return null;
        }
    }

    private static string TryGetCommandVerb(IContextMenu ctxMenu, uint cmdOffset)
    {
        const int bufferChars = 256;
        IntPtr buffer = Marshal.AllocHGlobal(bufferChars * 2);
        try
        {
            for (int i = 0; i < bufferChars * 2; i++) Marshal.WriteByte(buffer, i, 0);
            if (ctxMenu.GetCommandString(new UIntPtr(cmdOffset), GCS_VERBW, IntPtr.Zero, buffer, bufferChars) == 0)
            {
                string? wide = Marshal.PtrToStringUni(buffer);
                if (!string.IsNullOrWhiteSpace(wide)) return wide.Trim();
            }

            for (int i = 0; i < bufferChars * 2; i++) Marshal.WriteByte(buffer, i, 0);
            if (ctxMenu.GetCommandString(new UIntPtr(cmdOffset), GCS_VERBA, IntPtr.Zero, buffer, bufferChars) == 0)
            {
                string? ansi = Marshal.PtrToStringAnsi(buffer);
                if (!string.IsNullOrWhiteSpace(ansi)) return ansi.Trim();
            }
        }
        catch
        {
            // Some shell extensions do not expose canonical verb strings
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return string.Empty;
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj))
        {
            Marshal.ReleaseComObject(obj);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeActiveSession();
        foreach (var s in _retiringSessions) s.Dispose();
        _retiringSessions.Clear();
        _hostWindow.Dispose();
    }

    // Native COM, GDI & Menu P/Invokes
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MENUITEMINFOW
    {
        public uint cbSize;
        public uint fMask;
        public uint fType;
        public uint fState;
        public uint wID;
        public IntPtr hSubMenu;
        public IntPtr hbmpChecked;
        public IntPtr hbmpUnchecked;
        public UIntPtr dwItemData;
        public IntPtr dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public IntPtr lpParameters;
        public IntPtr lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr lpTitle;
        public IntPtr lpVerbW;
        public IntPtr lpParametersW;
        public IntPtr lpDirectoryW;
        public IntPtr lpTitleW;
        public Win32Native.POINT ptInvoke;
    }

    [ComImport]
    [Guid("000214E6-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, ref uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
        [PreserveSig] int EnumObjects(IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
        [PreserveSig] int GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint rgfInOut);
        [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    }

    [ComImport]
    [Guid("000214E4-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [ComImport]
    [Guid("000214F4-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport]
    [Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr hMenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr plResult);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetDesktopFolder(out IShellFolder ppshf);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv, out IntPtr ppidlLast);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderIDList(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppidl);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMenuItemInfoW(IntPtr hMenu, uint uItem, bool fByPosition, ref MENUITEMINFOW lpmii);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMenuStringW(IntPtr hMenu, uint uIDItem, StringBuilder lpString, int cchMax, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);
}
