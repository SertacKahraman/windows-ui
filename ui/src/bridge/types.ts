export type AppGlyphId =
  | 'files'
  | 'browser'
  | 'mail'
  | 'gallery'
  | 'messages'
  | 'music'
  | 'notes'
  | 'store'
  | 'settings'
  | 'calendar'
  | 'wps'
  | 'vscode'
  | 'terminal'
  | 'spotify';

export type IconStyleMode = 'light-tile' | 'dark-tile' | 'original';

export interface DockApp {
  id: string;
  name: string;
  windowTitle?: string;
  glyphId: AppGlyphId;
  /** Real Windows .exe / UWP icon as base64 PNG data URL when hosted in WebView2 */
  iconDataUrl?: string;
  iconAccentHex?: string;
  iconFullBleed?: boolean;
  iconLightMono?: boolean;
  pinned: boolean;
  running: boolean;
  focused: boolean;
  minimized: boolean;
  windowCount: number;
  badgeCount?: number;
}

export interface HiddenTrayItem {
  id: string;
  name: string;
  status: string;
  accent: 'blue' | 'emerald' | 'amber' | 'violet';
}

export interface DesktopItem {
  id: string;
  path: string;
  name: string;
  extension: string;
  kind: 'folder' | 'image' | 'app' | 'file' | 'recycle-bin';
  isPublic: boolean;
  iconDataUrl?: string;
  col?: number | null;
  row?: number | null;
}

export interface DriveUsage {
  name: string;
  label: string;
  usedGb: number;
  totalGb: number;
  usedPercent: number;
}

export interface SystemStatus {
  wifiConnected: boolean;
  networkType?: 'none' | 'wifi' | 'ethernet';
  wifiSsid: string;
  wifiStrength: 0 | 1 | 2 | 3;
  wifiSignalPercent?: number;
  volume: number;
  muted: boolean;
  hasBattery: boolean;
  batteryPercent: number;
  batteryCharging: boolean;
  batteryRemainingText: string;
  keyboardLayout: string;
  hiddenTrayApps: HiddenTrayItem[];
  windowsTaskbarHidden: boolean;
  cpuPercent: number;
  ramPercent: number;
  systemUsesLightTheme?: boolean;
  netDownBps?: number;
  netUpBps?: number;
  drives?: DriveUsage[];
}

export interface ShellMenuItem {
  id: number;
  label: string;
  shortcut?: string | null;
  kind: 'item' | 'separator' | 'submenu';
  verb?: string | null;
  iconDataUrl?: string | null;
  checked?: boolean;
  disabled?: boolean;
  isDefault?: boolean;
  submenuKey?: string | null;
  children?: ShellMenuItem[] | null;
}

export interface ShellMenuSession {
  sessionId: number;
  x: number;
  y: number;
  title?: string | null;
  items: ShellMenuItem[];
}

export type ShellThemeMode = 'adaptive' | 'scrim' | 'dark' | 'light';

export type DockBehaviorMode = 'intellihide' | 'autohide' | 'always';

export interface WidgetPosition {
  x: number;
  y: number;
}

export interface TimerState {
  isActive: boolean;
  isPaused: boolean;
  isFinished: boolean;
  totalSeconds: number;
  remainingSeconds: number;
  label: string;
}

export interface ShellSettings {
  theme: ShellThemeMode;
  iconStyle: IconStyleMode;
  dockMode?: DockBehaviorMode;
  dockMagnification?: boolean;
  showDesktopWidgets: boolean;
  showDesktopIcons: boolean;
  invertedLayout?: boolean;
  language?: string;
  targetMonitorDevice?: string;
  islandHudEnabled?: boolean;
  islandHudVolumeBrightness?: boolean;
  islandHudPowerDevices?: boolean;
  islandHudClipboard?: boolean;
  islandHudCapsLock?: boolean;
  islandLiveDownloads?: boolean;
  islandLiveTimer?: boolean;
  showCalendarWidget?: boolean;
  showWeatherWidget?: boolean;
  showClockWidget?: boolean;
  showSystemWidget?: boolean;
  showTimerWidget?: boolean;
  showNotesWidget?: boolean;
  showPhotoWidget?: boolean;
  weatherUnit?: 'c' | 'f';
  clockStyle?: 'flip' | 'analog' | 'digital';
  widgetPhotoPaths?: string[];
  widgetPositions?: Record<string, WidgetPosition>;
  activeWidgets?: string[];
}

export interface UiLocaleBundle {
  code: string;
  culture: string;
  isRtl: boolean;
  strings: Record<string, string>;
}

export interface AdaptiveZones {
  left: 'dark' | 'light';
  center: 'dark' | 'light';
  right: 'dark' | 'light';
}

export interface ShellFeedback {
  id: number;
  label: string;
  detail?: string;
}

export interface ActiveAppInfo {
  name: string;
  windowTitle?: string;
  hasActiveWindow: boolean;
  isTopmost: boolean;
  isMaximized: boolean;
}

export interface MediaSessionInfo {
  hasMedia: boolean;
  isPlaying: boolean;
  title: string;
  artist: string;
  sourceApp: string;
  thumbnailDataUrl?: string;
  siteIconDataUrl?: string;
  accentHex?: string;
  positionSeconds?: number;
  durationSeconds?: number;
  canSeek?: boolean;
}

export interface SertachUIState {
  isNativeHost: boolean;
  apps: DockApp[];
  activeApp: ActiveAppInfo;
  media: MediaSessionInfo;
  desktopItems: DesktopItem[];
  system: SystemStatus;
  settings: ShellSettings;
  adaptiveZones: AdaptiveZones;
  topAdaptiveZones: AdaptiveZones;
  dockHidden: boolean;
  islandExpanded: boolean;
  locale?: UiLocaleBundle;
  timer?: TimerState;
  widgetPhotoDataUrls?: string[];
  lastFeedback: ShellFeedback | null;
}

export interface SertachUIBridge {
  readonly isNativeHost: boolean;
  getState(): SertachUIState;
  subscribe(listener: (state: SertachUIState) => void): () => void;
  activateApp(appId: string): void;
  closeApp(appId: string): void;
  togglePin(appId: string): void;
  reorderPinnedApps(orderedIds: string[]): void;
  pinAppAt(appId: string, targetIndex: number): void;
  dockDragStart(): void;
  dockDragEnd(): void;
  onDockExternalDragMove(listener: (x: number) => void): () => void;
  onDockExternalDragEnd(listener: () => void): () => void;
  setVolume(volume: number): void;
  toggleMute(): void;
  cycleKeyboardLayout(): void;
  toggleWifi(): void;
  toggleWindowsTaskbar(): void;
  triggerAction(
    action:
      | 'start'
      | 'search'
      | 'windows-search'
      | 'app-drawer'
      | 'screenshot'
      | 'projection'
      | 'control-center'
      | 'celia'
      | 'calendar'
      | 'system-tray'
      | 'tray-item'
      | 'widget-gallery',
    payload?: string,
    anchorX?: number,
    fromTop?: boolean
  ): void;
  openTopMenu(
    menu: 'system' | 'app' | 'window' | 'desktop' | 'tools',
    anchorLeftX: number
  ): void;
  mediaPlayPause(): void;
  mediaNext(): void;
  mediaPrevious(): void;
  expandIsland(): void;
  collapseIsland(): void;
  desktopOpen(path: string): void;
  desktopReveal(path: string): void;
  desktopRename(path: string, newName: string): void;
  desktopRecycle(path: string): void;
  desktopEmptyRecycleBin(): void;
  desktopNewFolder(): void;
  desktopMove(path: string, col: number, row: number, maxCols?: number, maxRows?: number): void;
  desktopMoveBatch(
    moves: Array<{ path: string; col: number; row: number }>,
    maxCols?: number,
    maxRows?: number
  ): void;
  desktopExternalDrop(
    files: File[],
    opts: {
      col: number;
      row: number;
      maxCols: number;
      maxRows: number;
      targetFolderPath?: string;
      ctrlKey: boolean;
      shiftKey: boolean;
      altKey: boolean;
    }
  ): void;
  desktopDropIntoTarget(
    sourcePaths: string[],
    targetFolderPath: string,
    opts: { ctrlKey: boolean; shiftKey: boolean; altKey: boolean }
  ): void;
  desktopDragStart(sourcePaths: string[]): void;
  desktopDragEnd(): void;
  desktopBeginNativeDrag(sourcePaths: string[]): void;
  onNativeDragHandoff(listener: () => void): () => void;
  onNativeDragEnded(listener: () => void): () => void;
  desktopReportGridMetrics(maxCols: number, maxRows: number): void;
  desktopSort(sortBy: 'name' | 'kind' | 'date'): void;
  desktopRefresh(): void;
  onDesktopRefreshPulse(listener: () => void): () => void;
  desktopWallpaperSettings(): void;
  desktopToggleWidgets(): void;
  desktopToggleIcons(): void;
  desktopRequestContextMenu(x: number, y: number, path?: string): void;
  desktopExpandSubmenu(sessionId: number, submenuKey: string): void;
  desktopInvokeMenuCommand(sessionId: number, cmdId: number): void;
  desktopCloseMenu(sessionId: number): void;
  onDesktopMenuData(listener: (session: ShellMenuSession) => void): () => void;
  onDesktopSubmenuData(
    listener: (data: { sessionId: number; submenuKey: string; items: ShellMenuItem[] }) => void
  ): () => void;
  onRenameRequest(listener: (path: string) => void): () => void;
  showNativeTooltip(
    label: string,
    status: string | null,
    x: number,
    fromTop?: boolean,
    appId?: string
  ): void;
  hideNativeTooltip(): void;
  showNativeVolumeHud(
    volume: number,
    muted: boolean,
    x: number,
    fromTop?: boolean
  ): void;
  openNativeDockMenu(appId: string, x: number): void;
  openNativeTrayMenu(x: number, fromTop?: boolean): void;
  widgetMove(widgetId: string, x: number, y: number): void;
  widgetResetPositions(): void;
  widgetToggleClockStyle(): void;
  widgetHide(widgetId: string): void;
  widgetToggle(widgetId: string): void;
  widgetOpenGallery(): void;
  onOpenWidgetGallery(listener: () => void): () => void;
  widgetPickPhoto(): void;
  widgetPickPhotoFolder(): void;
  widgetClearPhotos(): void;
  timerStart(minutes: number): void;
  timerTogglePause(): void;
  timerAddMinutes(minutes: number): void;
  timerCancel(): void;
  timerDismiss(): void;
  systemLockScreen(): void;
  systemOpenSettings(): void;
  systemOpenPath(path: string): void;
  simulateExternalWindow(): void;
}
