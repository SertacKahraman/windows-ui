import { createInitialMockState, EXTRA_SIMULATED_APPS } from './mockDesktop';
import type {
  SertachUIBridge,
  SertachUIState,
  ShellMenuItem,
  ShellMenuSession,
} from './types';

interface WebView2Host {
  postMessage: (message: unknown) => void;
  postMessageWithAdditionalObjects?: (
    message: unknown,
    additionalObjects: unknown[]
  ) => void;
  addEventListener: (
    type: 'message',
    listener: (event: { data: unknown }) => void
  ) => void;
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebView2Host;
    };
  }
}

class DefaultSertachUIBridge implements SertachUIBridge {
  public readonly isNativeHost: boolean;
  private state: SertachUIState;
  private listeners = new Set<(state: SertachUIState) => void>();
  private renameListeners = new Set<(path: string) => void>();
  private menuDataListeners = new Set<(session: ShellMenuSession) => void>();
  private submenuDataListeners = new Set<
    (data: { sessionId: number; submenuKey: string; items: ShellMenuItem[] }) => void
  >();
  private nativeDragHandoffListeners = new Set<() => void>();
  private nativeDragEndedListeners = new Set<() => void>();
  private dockExternalDragMoveListeners = new Set<(x: number) => void>();
  private dockExternalDragEndListeners = new Set<() => void>();
  private openWidgetGalleryListeners = new Set<() => void>();
  private desktopRefreshPulseListeners = new Set<() => void>();
  private feedbackCounter = 0;
  private extraAppCursor = 0;

  constructor() {
    const webview = typeof window !== 'undefined' ? window.chrome?.webview : undefined;
    this.isNativeHost = Boolean(webview);

    const initial = createInitialMockState();
    this.state = this.isNativeHost
      ? {
          ...initial,
          isNativeHost: true,
          apps: [], // Populated immediately by C# WindowTrackerService
          desktopItems: [],
          media: {
            hasMedia: false,
            isPlaying: false,
            title: '',
            artist: '',
            sourceApp: '',
          },
        }
      : initial;

    if (webview) {
      webview.addEventListener('message', (event) => {
        this.handleNativeMessage(event.data);
      });
      const mode =
        typeof window !== 'undefined'
          ? new URLSearchParams(window.location.search).get('mode') ?? undefined
          : undefined;
      webview.postMessage({ type: 'shell:ready', payload: mode });
    }
  }

  public getState(): SertachUIState {
    return this.state;
  }

  public subscribe(listener: (state: SertachUIState) => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  private emit(nextState: SertachUIState) {
    this.state = nextState;
    for (const listener of this.listeners) {
      listener(this.state);
    }
  }

  private notify(label: string, detail?: string) {
    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      lastFeedback: { id: this.feedbackCounter, label, detail },
    });
  }

  private postToNative(type: string, payload?: Record<string, unknown>) {
    if (this.isNativeHost && window.chrome?.webview) {
      window.chrome.webview.postMessage({ type, ...payload });
    }
  }

  private handleNativeMessage(data: unknown) {
    let parsed = data;
    if (typeof data === 'string') {
      try {
        parsed = JSON.parse(data);
      } catch {
        return;
      }
    }
    if (!parsed || typeof parsed !== 'object') return;
    const msg = parsed as {
      type?: string;
      path?: string;
      x?: number;
      sessionId?: number;
      submenuKey?: string;
      items?: ShellMenuItem[];
      payload?: unknown;
    };
    if (msg.type === 'desktop:startRename' && msg.path) {
      for (const listener of this.renameListeners) listener(msg.path);
      return;
    }
    if (msg.type === 'desktop:handoffNativeDrag') {
      for (const listener of this.nativeDragHandoffListeners) listener();
      return;
    }
    if (msg.type === 'desktop:nativeDragEnded') {
      for (const listener of this.nativeDragEndedListeners) listener();
      return;
    }
    if (msg.type === 'dock:externalDragMove' && typeof msg.x === 'number') {
      for (const listener of this.dockExternalDragMoveListeners) listener(msg.x);
      return;
    }
    if (msg.type === 'dock:externalDragEnd') {
      for (const listener of this.dockExternalDragEndListeners) listener();
      return;
    }
    if (msg.type === 'widget:openGallery') {
      for (const listener of this.openWidgetGalleryListeners) listener();
      return;
    }
    if (msg.type === 'desktop:refreshPulse') {
      for (const listener of this.desktopRefreshPulseListeners) listener();
      return;
    }
    if (msg.type === 'desktop:menuData' && msg.payload) {
      const session = msg.payload as ShellMenuSession;
      for (const listener of this.menuDataListeners) listener(session);
      return;
    }
    if (
      msg.type === 'desktop:submenuData' &&
      typeof msg.sessionId === 'number' &&
      msg.submenuKey &&
      Array.isArray(msg.items)
    ) {
      const data = {
        sessionId: msg.sessionId,
        submenuKey: msg.submenuKey,
        items: msg.items,
      };
      for (const listener of this.submenuDataListeners) listener(data);
      return;
    }
    if (msg.type === 'shell:state' && msg.payload) {
      const p = msg.payload as Partial<SertachUIState>;
      this.emit({
        ...this.state,
        ...(p.apps !== undefined ? { apps: p.apps } : {}),
        ...(p.desktopItems !== undefined ? { desktopItems: p.desktopItems } : {}),
        ...(p.dockHidden !== undefined ? { dockHidden: p.dockHidden } : {}),
        ...(p.islandExpanded !== undefined ? { islandExpanded: p.islandExpanded } : {}),
        ...(p.system ? { system: { ...this.state.system, ...p.system } } : {}),
        ...(p.settings ? { settings: { ...this.state.settings, ...p.settings } } : {}),
        ...(p.adaptiveZones
          ? { adaptiveZones: { ...this.state.adaptiveZones, ...p.adaptiveZones } }
          : {}),
        ...(p.topAdaptiveZones
          ? { topAdaptiveZones: { ...this.state.topAdaptiveZones, ...p.topAdaptiveZones } }
          : {}),
        ...(p.activeApp ? { activeApp: { ...this.state.activeApp, ...p.activeApp } } : {}),
        ...(p.media ? { media: { ...this.state.media, ...p.media } } : {}),
        ...(p.locale ? { locale: p.locale } : {}),
        ...(p.timer ? { timer: p.timer } : {}),
        ...(p.widgetPhotoDataUrls !== undefined
          ? { widgetPhotoDataUrls: p.widgetPhotoDataUrls }
          : {}),
        isNativeHost: true,
      });
    }
  }

  public activateApp(appId: string) {
    this.postToNative('dock:activate', { appId });
    if (this.isNativeHost) return;

    const target = this.state.apps.find((a) => a.id === appId);
    if (!target) return;

    let feedbackLabel = '';
    let feedbackDetail = '';

    const apps = this.state.apps.map((app) => {
      if (app.id !== appId) {
        return { ...app, focused: false };
      }
      if (!app.running) {
        feedbackLabel = `${app.name} başlatıldı`;
        feedbackDetail = 'Win32 Process Launch (Simülasyon)';
        return {
          ...app,
          running: true,
          focused: true,
          minimized: false,
          windowCount: 1,
          windowTitle: app.windowTitle ?? `${app.name} — Ana Pencere`,
          badgeCount: undefined,
        };
      }
      if (app.focused && !app.minimized) {
        feedbackLabel = `${app.name} küçültüldü`;
        feedbackDetail = 'ShowWindow(SW_MINIMIZE)';
        return { ...app, focused: false, minimized: true };
      }
      feedbackLabel = `${app.name} öne getirildi`;
      feedbackDetail = app.windowTitle ?? 'SetForegroundWindow';
      return { ...app, focused: true, minimized: false, badgeCount: undefined };
    });

    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      apps,
      lastFeedback: {
        id: this.feedbackCounter,
        label: feedbackLabel,
        detail: feedbackDetail,
      },
    });
  }

  public closeApp(appId: string) {
    this.postToNative('dock:close', { appId });
    if (this.isNativeHost) return;

    const target = this.state.apps.find((a) => a.id === appId);
    if (!target) return;

    const apps = this.state.apps
      .map((app) => {
        if (app.id !== appId) return app;
        return {
          ...app,
          running: false,
          focused: false,
          minimized: false,
          windowCount: 0,
        };
      })
      .filter((app) => app.pinned || app.running);

    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      apps,
      lastFeedback: {
        id: this.feedbackCounter,
        label: `${target.name} kapatıldı`,
        detail: 'WM_CLOSE gönderildi',
      },
    });
  }

  public togglePin(appId: string) {
    this.postToNative('dock:togglePin', { appId });
    if (this.isNativeHost) return;

    const target = this.state.apps.find((a) => a.id === appId);
    if (!target) return;

    const nextPinned = !target.pinned;
    const apps = this.state.apps
      .map((app) => (app.id === appId ? { ...app, pinned: nextPinned } : app))
      .filter((app) => app.pinned || app.running);

    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      apps,
      lastFeedback: {
        id: this.feedbackCounter,
        label: nextPinned
          ? `${target.name} dock'a sabitlendi`
          : `${target.name} sabitlemesi kaldırıldı`,
      },
    });
  }

  public reorderPinnedApps(orderedIds: string[]) {
    if (orderedIds.length === 0) return;

    // Optimistic local reorder (zero snap-back flash before C# broadcasts back)
    const pinnedById = new Map(
      this.state.apps.filter((a) => a.pinned).map((a) => [a.id.toLowerCase(), a])
    );
    const reorderedPinned: typeof this.state.apps = [];
    const seen = new Set<string>();
    for (const id of orderedIds) {
      const key = id.toLowerCase();
      const found = pinnedById.get(key);
      if (found && !seen.has(key)) {
        seen.add(key);
        reorderedPinned.push(found);
      }
    }
    for (const app of this.state.apps) {
      if (app.pinned && !seen.has(app.id.toLowerCase())) {
        reorderedPinned.push(app);
      }
    }
    const unpinned = this.state.apps.filter((a) => !a.pinned);
    this.emit({ ...this.state, apps: [...reorderedPinned, ...unpinned] });

    this.postToNative('dock:reorderPinned', { orderedIds });
  }

  public pinAppAt(appId: string, targetIndex: number) {
    if (!appId) return;

    // Optimistic local pin & insert at targetIndex
    const target = this.state.apps.find((a) => a.id === appId);
    if (target) {
      const otherPinned = this.state.apps.filter((a) => a.pinned && a.id !== appId);
      const otherUnpinned = this.state.apps.filter((a) => !a.pinned && a.id !== appId);
      const clamped = Math.max(0, Math.min(targetIndex, otherPinned.length));
      const nextPinned = [...otherPinned];
      nextPinned.splice(clamped, 0, { ...target, pinned: true });
      this.emit({ ...this.state, apps: [...nextPinned, ...otherUnpinned] });
    }

    this.postToNative('dock:pinAt', { appId, targetIndex });
  }

  public dockDragStart() {
    this.postToNative('dock:dragStart');
  }

  public dockDragEnd() {
    this.postToNative('dock:dragEnd');
  }

  public onDockExternalDragMove(listener: (x: number) => void): () => void {
    this.dockExternalDragMoveListeners.add(listener);
    return () => {
      this.dockExternalDragMoveListeners.delete(listener);
    };
  }

  public onDockExternalDragEnd(listener: () => void): () => void {
    this.dockExternalDragEndListeners.add(listener);
    return () => {
      this.dockExternalDragEndListeners.delete(listener);
    };
  }

  public setVolume(volume: number) {
    const clamped = Math.max(0, Math.min(100, Math.round(volume)));
    this.postToNative('system:setVolume', { volume: clamped });
    if (this.isNativeHost) return;

    this.emit({
      ...this.state,
      system: {
        ...this.state.system,
        volume: clamped,
        muted: clamped === 0,
      },
    });
  }

  public toggleMute() {
    this.postToNative('system:toggleMute');
    if (this.isNativeHost) return;

    const nextMuted = !this.state.system.muted;
    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      system: {
        ...this.state.system,
        muted: nextMuted,
      },
      lastFeedback: {
        id: this.feedbackCounter,
        label: nextMuted ? 'Ses kapatıldı' : `Ses açıldı (%${this.state.system.volume})`,
        detail: 'Core Audio API',
      },
    });
  }

  public cycleKeyboardLayout() {
    this.postToNative('system:cycleKeyboardLayout');
    if (this.isNativeHost) return;

    const nextLayout = this.state.system.keyboardLayout === 'TR' ? 'EN' : 'TR';
    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      system: {
        ...this.state.system,
        keyboardLayout: nextLayout,
      },
      lastFeedback: {
        id: this.feedbackCounter,
        label: nextLayout === 'TR' ? 'Klavye: Türkçe Q (TR)' : 'Keyboard: English US (EN)',
      },
    });
  }

  public toggleWifi() {
    this.postToNative('system:toggleWifi');
    if (this.isNativeHost) return;

    const nextConnected = !this.state.system.wifiConnected;
    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      system: {
        ...this.state.system,
        wifiConnected: nextConnected,
        wifiStrength: nextConnected ? 3 : 0,
      },
      lastFeedback: {
        id: this.feedbackCounter,
        label: nextConnected
          ? `Wi-Fi bağlandı (${this.state.system.wifiSsid})`
          : 'Wi-Fi bağlantısı kesildi',
      },
    });
  }

  public toggleWindowsTaskbar() {
    this.postToNative('shell:toggleWindowsTaskbar');
    if (this.isNativeHost) return;

    const nextHidden = !this.state.system.windowsTaskbarHidden;
    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      system: {
        ...this.state.system,
        windowsTaskbarHidden: nextHidden,
      },
      lastFeedback: {
        id: this.feedbackCounter,
        label: nextHidden
          ? 'Windows görev çubuğu gizlendi'
          : 'Windows görev çubuğu geri getirildi',
        detail: 'Shell_TrayWnd + SHAppBarMessage',
      },
    });
  }

  public triggerAction(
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
    fromTop = false
  ) {
    this.postToNative(`action:${action}`, {
      ...(payload ? { payload } : {}),
      ...(anchorX !== undefined ? { x: anchorX } : {}),
      fromTop,
    });
    if (this.isNativeHost) return;

    const map: Record<typeof action, [string, string]> = {
      start: ['Sertach UI Başlat', 'Windows Başlat tetiklendi'],
      search: ['Global Arama', 'Windows Arama tetiklendi'],
      'windows-search': ['Windows Search', 'Windows’un yerel arama paneli (Win+S)'],
      'app-drawer': ['Uygulamalar', 'Başlat / Uygulama menüsü'],
      screenshot: ['Ekran Alıntısı', 'Win+Shift+S tetiklendi'],
      projection: ['Çoklu Ekran / Yansıtma', 'Win+P tetiklendi'],
      'control-center': ['Kontrol Merkezi', 'Win+A tetiklendi'],
      celia: ['Sertach UI Menüsü', 'Ayarlar ve görev çubuğu kontrolleri'],
      calendar: ['Takvim & Bildirimler', 'Win+N tetiklendi'],
      'system-tray': ['Sistem Tepsisi', 'Arka plan uygulamaları'],
      'tray-item': [payload ?? 'Sistem Tepsisi', 'Arka plan uygulama simgesi'],
      'widget-gallery': ['Widget Kütüphanesi', 'Widget galerisi açıldı'],
    };

    const [label, detail] = map[action];
    this.notify(label, detail);
  }

  public openTopMenu(
    menu: 'system' | 'app' | 'window' | 'desktop' | 'tools',
    anchorLeftX: number
  ) {
    this.postToNative('topbar:openMenu', {
      menu,
      x: anchorLeftX,
      fromTop: true,
    });
    if (this.isNativeHost) return;

    const labels: Record<typeof menu, string> = {
      system: 'Sistem Menüsü',
      app: `${this.state.activeApp.name} Menüsü`,
      window: 'Pencere Düzeni Menüsü',
      desktop: 'Masaüstü Menüsü',
      tools: 'Araçlar Menüsü',
    };
    this.notify(labels[menu], 'Windows yerel açılır menü');
  }

  public mediaPlayPause() {
    this.postToNative('media:playPause');
    if (this.isNativeHost) return;
    const nextPlaying = !this.state.media.isPlaying;
    this.emit({
      ...this.state,
      media: { ...this.state.media, isPlaying: nextPlaying },
    });
  }

  public mediaNext() {
    this.postToNative('media:next');
    if (this.isNativeHost) return;
    this.notify('Sonraki parça', this.state.media.sourceApp);
  }

  public mediaPrevious() {
    this.postToNative('media:previous');
    if (this.isNativeHost) return;
    this.notify('Önceki parça', this.state.media.sourceApp);
  }

  public expandIsland() {
    this.postToNative('island:expand');
    if (this.isNativeHost) return;
    this.emit({ ...this.state, islandExpanded: true });
  }

  public collapseIsland() {
    this.postToNative('island:collapse');
    if (this.isNativeHost) return;
    this.emit({ ...this.state, islandExpanded: false });
  }

  public desktopOpen(path: string) {
    this.postToNative('desktop:open', { path });
  }

  public desktopReveal(path: string) {
    this.postToNative('desktop:reveal', { path });
  }

  public desktopRename(path: string, newName: string) {
    this.postToNative('desktop:rename', { path, newName });
    if (this.isNativeHost) return;
    this.emit({
      ...this.state,
      desktopItems: this.state.desktopItems.map((i) =>
        i.path === path ? { ...i, name: newName } : i
      ),
    });
  }

  public desktopRecycle(path: string) {
    this.postToNative('desktop:recycle', { path });
    if (this.isNativeHost) return;
    this.emit({
      ...this.state,
      desktopItems: this.state.desktopItems.filter((i) => i.path !== path),
    });
  }

  public desktopEmptyRecycleBin() {
    this.postToNative('desktop:emptyRecycleBin');
  }

  public desktopNewFolder() {
    this.postToNative('desktop:newFolder');
  }

  public desktopMove(
    path: string,
    col: number,
    row: number,
    maxCols?: number,
    maxRows?: number
  ) {
    this.desktopMoveBatch([{ path, col, row }], maxCols, maxRows);
  }

  public desktopMoveBatch(
    moves: Array<{ path: string; col: number; row: number }>,
    maxCols?: number,
    maxRows?: number
  ) {
    if (moves.length === 0) return;

    this.postToNative('desktop:moveBatch', {
      moves,
      ...(maxCols ? { maxCols } : {}),
      ...(maxRows ? { maxRows } : {}),
    });

    // Apply identical optimistic collision-free move/swap locally IMMEDIATELY so there is ZERO snap-back flash
    const cols = Math.max(1, maxCols ?? 16);
    const rows = Math.max(1, maxRows ?? 7);
    const moveByPath = new Map(moves.map((m) => [m.path.toLowerCase(), m]));

    const nextItems = this.state.desktopItems.map((it) => ({ ...it }));
    const occupiedStatic = new Map<string, (typeof nextItems)[number]>();
    const movingItems: Array<{
      item: (typeof nextItems)[number];
      fromCol: number;
      fromRow: number;
      toCol: number;
      toRow: number;
    }> = [];

    for (const item of nextItems) {
      const key = item.path.toLowerCase();
      const mv = moveByPath.get(key);
      if (mv) {
        movingItems.push({
          item,
          fromCol: item.col ?? 0,
          fromRow: item.row ?? 0,
          toCol: Math.max(0, Math.min(cols - 1, mv.col)),
          toRow: Math.max(0, Math.min(rows - 1, mv.row)),
        });
      } else if (item.col != null && item.row != null) {
        occupiedStatic.set(`${item.col}:${item.row}`, item);
      }
    }

    const finalOccupied = new Set<string>(occupiedStatic.keys());
    const displaced: Array<{
      item: (typeof nextItems)[number];
      prefCol: number;
      prefRow: number;
    }> = [];
    const placedMoving = new Set<string>();

    const findNearestFree = (
      targetC: number,
      targetR: number,
      taken: Set<string>
    ): { col: number; row: number } => {
      const bc = Math.max(0, Math.min(cols - 1, targetC));
      const br = Math.max(0, Math.min(rows - 1, targetR));
      if (!taken.has(`${bc}:${br}`)) return { col: bc, row: br };
      let bestC = bc;
      let bestR = br;
      let bestD = Number.MAX_SAFE_INTEGER;
      for (let c = 0; c < cols; c++) {
        for (let r = 0; r < rows; r++) {
          if (taken.has(`${c}:${r}`)) continue;
          const d = (c - bc) * (c - bc) + (r - br) * (r - br);
          if (d < bestD) {
            bestD = d;
            bestC = c;
            bestR = r;
          }
        }
      }
      return { col: bestC, row: bestR };
    };

    for (const mv of movingItems) {
      let tc = mv.toCol;
      let tr = mv.toRow;
      if (placedMoving.has(`${tc}:${tr}`)) {
        const alt = findNearestFree(tc, tr, placedMoving);
        tc = alt.col;
        tr = alt.row;
      }
      const slotKey = `${tc}:${tr}`;
      const occ = occupiedStatic.get(slotKey);
      if (occ) {
        occupiedStatic.delete(slotKey);
        finalOccupied.delete(slotKey);
        displaced.push({ item: occ, prefCol: mv.fromCol, prefRow: mv.fromRow });
      }
      placedMoving.add(slotKey);
      finalOccupied.add(slotKey);
      mv.item.col = tc;
      mv.item.row = tr;
    }

    for (const disp of displaced) {
      const dest = findNearestFree(disp.prefCol, disp.prefRow, finalOccupied);
      finalOccupied.add(`${dest.col}:${dest.row}`);
      disp.item.col = dest.col;
      disp.item.row = dest.row;
    }

    this.emit({
      ...this.state,
      desktopItems: nextItems,
    });
  }

  public desktopReportGridMetrics(maxCols: number, maxRows: number) {
    this.postToNative('desktop:gridMetrics', { maxCols, maxRows });
  }

  public desktopExternalDrop(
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
  ) {
    if (files.length === 0) return;
    const wv = typeof window !== 'undefined' ? window.chrome?.webview : undefined;
    if (this.isNativeHost && wv?.postMessageWithAdditionalObjects) {
      wv.postMessageWithAdditionalObjects(
        {
          type: 'desktop:externalDrop',
          col: opts.col,
          row: opts.row,
          maxCols: opts.maxCols,
          maxRows: opts.maxRows,
          targetFolderPath: opts.targetFolderPath,
          ctrlKey: opts.ctrlKey,
          shiftKey: opts.shiftKey,
          altKey: opts.altKey,
        },
        files
      );
    }
  }

  public desktopDropIntoTarget(
    sourcePaths: string[],
    targetFolderPath: string,
    opts: { ctrlKey: boolean; shiftKey: boolean; altKey: boolean }
  ) {
    if (sourcePaths.length === 0 || !targetFolderPath) return;

    this.postToNative('desktop:dropIntoTarget', {
      sourcePaths,
      targetFolderPath,
      ctrlKey: opts.ctrlKey,
      shiftKey: opts.shiftKey,
      altKey: opts.altKey,
    });

    // Optimistic removal when moving items off the desktop into a folder or Recycle Bin
    const isMove = !opts.ctrlKey && !opts.altKey;
    if (isMove) {
      const removed = new Set(sourcePaths.map((p) => p.toLowerCase()));
      const nextItems = this.state.desktopItems.filter(
        (it) => !removed.has(it.path.toLowerCase())
      );
      if (nextItems.length !== this.state.desktopItems.length) {
        this.emit({ ...this.state, desktopItems: nextItems });
      }
    }
  }

  public desktopDragStart(sourcePaths: string[]) {
    if (sourcePaths.length === 0) return;
    this.postToNative('desktop:dragStart', { sourcePaths });
  }

  public desktopDragEnd() {
    this.postToNative('desktop:dragEnd');
  }

  public desktopBeginNativeDrag(sourcePaths: string[]) {
    if (sourcePaths.length === 0) return;
    this.postToNative('desktop:beginNativeDrag', { sourcePaths });
  }

  public onNativeDragHandoff(listener: () => void): () => void {
    this.nativeDragHandoffListeners.add(listener);
    return () => {
      this.nativeDragHandoffListeners.delete(listener);
    };
  }

  public onNativeDragEnded(listener: () => void): () => void {
    this.nativeDragEndedListeners.add(listener);
    return () => {
      this.nativeDragEndedListeners.delete(listener);
    };
  }

  public desktopSort(sortBy: 'name' | 'kind' | 'date') {
    this.postToNative('desktop:sort', { payload: sortBy });
  }

  public desktopRefresh() {
    this.postToNative('desktop:refresh');
    if (this.isNativeHost) return;
    for (const listener of this.desktopRefreshPulseListeners) listener();
  }

  public onDesktopRefreshPulse(listener: () => void): () => void {
    this.desktopRefreshPulseListeners.add(listener);
    return () => {
      this.desktopRefreshPulseListeners.delete(listener);
    };
  }

  public desktopWallpaperSettings() {
    this.postToNative('desktop:wallpaperSettings');
  }

  public desktopToggleWidgets() {
    this.postToNative('desktop:toggleWidgets');
  }

  public desktopToggleIcons() {
    this.postToNative('desktop:toggleIcons');
  }

  public desktopRequestContextMenu(x: number, y: number, path?: string) {
    this.postToNative('desktop:requestContextMenu', path ? { x, y, path } : { x, y });
  }

  public desktopExpandSubmenu(sessionId: number, submenuKey: string) {
    this.postToNative('desktop:expandSubmenu', { sessionId, submenuKey });
  }

  public desktopInvokeMenuCommand(sessionId: number, cmdId: number) {
    this.postToNative('desktop:invokeMenuCommand', { sessionId, cmdId });
  }

  public desktopCloseMenu(sessionId: number) {
    this.postToNative('desktop:closeMenu', { sessionId });
  }

  public onDesktopMenuData(listener: (session: ShellMenuSession) => void): () => void {
    this.menuDataListeners.add(listener);
    return () => {
      this.menuDataListeners.delete(listener);
    };
  }

  public onDesktopSubmenuData(
    listener: (data: { sessionId: number; submenuKey: string; items: ShellMenuItem[] }) => void
  ): () => void {
    this.submenuDataListeners.add(listener);
    return () => {
      this.submenuDataListeners.delete(listener);
    };
  }

  public onRenameRequest(listener: (path: string) => void): () => void {
    this.renameListeners.add(listener);
    return () => {
      this.renameListeners.delete(listener);
    };
  }

  public showNativeTooltip(
    label: string,
    status: string | null,
    x: number,
    fromTop = false,
    appId?: string
  ) {
    this.postToNative('ui:hoverTooltip', { label, status, x, fromTop, appId });
  }

  public hideNativeTooltip() {
    this.postToNative('ui:hideTooltip');
  }

  public showNativeVolumeHud(
    volume: number,
    muted: boolean,
    x: number,
    fromTop = false
  ) {
    this.postToNative('ui:volumeHud', { volume, muted, x, fromTop });
  }

  public openNativeDockMenu(appId: string, x: number) {
    this.postToNative('ui:openDockMenu', { appId, x, fromTop: false });
  }

  public openNativeTrayMenu(x: number, fromTop = false) {
    this.postToNative('ui:openTrayMenu', { x, fromTop });
  }

  public widgetMove(widgetId: string, x: number, y: number) {
    this.postToNative('widget:move', { widgetId, x, y });
    if (this.isNativeHost) return;
    this.emit({
      ...this.state,
      settings: {
        ...this.state.settings,
        widgetPositions: {
          ...(this.state.settings.widgetPositions ?? {}),
          [widgetId]: { x, y },
        },
      },
    });
  }

  public widgetResetPositions() {
    this.postToNative('widget:resetPositions');
    if (this.isNativeHost) return;
    this.emit({
      ...this.state,
      settings: { ...this.state.settings, widgetPositions: {} },
    });
  }

  public widgetToggleClockStyle() {
    this.postToNative('widget:toggleClockStyle');
    if (this.isNativeHost) return;
    const next = this.state.settings.clockStyle === 'analog' ? 'flip' : 'analog';
    this.emit({
      ...this.state,
      settings: { ...this.state.settings, clockStyle: next },
    });
  }

  public widgetHide(widgetId: string) {
    this.postToNative('widget:hide', { widgetId });
    if (this.isNativeHost) return;
    const prev = this.state.settings.activeWidgets ?? [];
    this.emit({
      ...this.state,
      settings: {
        ...this.state.settings,
        activeWidgets: prev.filter((id) => id !== widgetId),
      },
    });
  }

  public widgetToggle(widgetId: string) {
    this.postToNative('widget:toggle', { widgetId });
    if (this.isNativeHost) return;
    const prev = this.state.settings.activeWidgets ?? [];
    const exists = prev.includes(widgetId);
    const next = exists ? prev.filter((id) => id !== widgetId) : [...prev, widgetId];
    this.emit({
      ...this.state,
      settings: {
        ...this.state.settings,
        showDesktopWidgets: true,
        activeWidgets: next,
      },
    });
  }

  public widgetOpenGallery() {
    this.postToNative('widget:openGallery');
    if (this.isNativeHost) return;
    for (const listener of this.openWidgetGalleryListeners) listener();
  }

  public onOpenWidgetGallery(listener: () => void): () => void {
    this.openWidgetGalleryListeners.add(listener);
    return () => {
      this.openWidgetGalleryListeners.delete(listener);
    };
  }

  public systemLockScreen() {
    this.postToNative('system:lockScreen');
  }

  public systemOpenSettings() {
    this.postToNative('system:openSettings');
  }

  public systemOpenPath(path: string) {
    this.postToNative('system:openPath', { path });
  }

  public widgetPickPhoto() {
    this.postToNative('widget:pickPhoto');
  }

  public widgetPickPhotoFolder() {
    this.postToNative('widget:pickPhotoFolder');
  }

  public widgetClearPhotos() {
    this.postToNative('widget:clearPhotos');
    if (this.isNativeHost) return;
    this.emit({ ...this.state, widgetPhotoDataUrls: [] });
  }

  public timerStart(minutes: number) {
    this.postToNative('timer:start', { minutes });
    if (this.isNativeHost) return;
    const total = Math.max(60, minutes * 60);
    this.emit({
      ...this.state,
      timer: {
        isActive: true,
        isPaused: false,
        isFinished: false,
        totalSeconds: total,
        remainingSeconds: total,
        label: 'Zamanlayıcı',
      },
    });
  }

  public timerTogglePause() {
    this.postToNative('timer:togglePause');
    if (this.isNativeHost || !this.state.timer) return;
    this.emit({
      ...this.state,
      timer: { ...this.state.timer, isPaused: !this.state.timer.isPaused },
    });
  }

  public timerAddMinutes(minutes: number) {
    this.postToNative('timer:addMinutes', { minutes });
    if (this.isNativeHost || !this.state.timer) return;
    const addSec = minutes * 60;
    this.emit({
      ...this.state,
      timer: {
        ...this.state.timer,
        totalSeconds: this.state.timer.totalSeconds + addSec,
        remainingSeconds: this.state.timer.remainingSeconds + addSec,
      },
    });
  }

  public timerCancel() {
    this.postToNative('timer:cancel');
    if (this.isNativeHost) return;
    this.emit({
      ...this.state,
      timer: {
        isActive: false,
        isPaused: false,
        isFinished: false,
        totalSeconds: 0,
        remainingSeconds: 0,
        label: '',
      },
    });
  }

  public timerDismiss() {
    this.postToNative('timer:dismiss');
    this.timerCancel();
  }

  public simulateExternalWindow() {
    if (this.isNativeHost) return;
    const candidate =
      EXTRA_SIMULATED_APPS[this.extraAppCursor % EXTRA_SIMULATED_APPS.length];
    this.extraAppCursor += 1;

    const exists = this.state.apps.some((a) => a.id === candidate.id);
    if (exists) {
      this.activateApp(candidate.id);
      return;
    }

    const apps = [
      ...this.state.apps.map((a) => ({ ...a, focused: false })),
      { ...candidate, running: true, focused: true, minimized: false },
    ];

    this.feedbackCounter += 1;
    this.emit({
      ...this.state,
      apps,
      lastFeedback: {
        id: this.feedbackCounter,
        label: `Yeni pencere algılandı: ${candidate.name}`,
        detail: 'SetWinEventHook (EVENT_OBJECT_CREATE)',
      },
    });
  }
}

export const sertachUIBridge: SertachUIBridge = new DefaultSertachUIBridge();
