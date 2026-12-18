import { useCallback, useEffect, useRef, useState } from 'react';
import { AnimatePresence } from 'framer-motion';
import { sertachUIBridge } from '../../bridge/sertachUIBridge';
import type {
  DesktopItem,
  SertachUIState,
  ShellMenuItem,
  ShellMenuSession,
} from '../../bridge/types';
import { DesktopContextMenu } from './DesktopContextMenu';
import {
  computeDesktopGridMetrics,
  DESKTOP_CELL_H,
  DESKTOP_CELL_W,
  DesktopIconGrid,
  type BlockedRect,
} from './DesktopIconGrid';
import { MacWidgets } from './MacWidgets';
import { tr } from '../../i18n/i18n';

interface DesktopSurfaceProps {
  shell: SertachUIState;
}

function mergeSubmenuItems(
  items: ShellMenuItem[],
  submenuKey: string,
  children: ShellMenuItem[]
): ShellMenuItem[] {
  return items.map((item) => {
    if (item.submenuKey === submenuKey) {
      return { ...item, children };
    }
    if (item.children && item.children.length > 0) {
      return {
        ...item,
        children: mergeSubmenuItems(item.children, submenuKey, children),
      };
    }
    return item;
  });
}

function buildMockDesktopMenu(
  shell: SertachUIState,
  x: number,
  y: number,
  item?: DesktopItem
): ShellMenuSession {
  const t = (key: string) => tr(shell.locale, key);
  if (item) {
    const isBin = item.kind === 'recycle-bin';
    return {
      sessionId: -1,
      x,
      y,
      title: item.name,
      items: isBin
        ? [
            { id: 101, label: t('common.open'), kind: 'item', verb: 'open', isDefault: true },
            { id: 0, label: '', kind: 'separator' },
            {
              id: 102,
              label: t('desktop.emptyRecycleBin'),
              kind: 'item',
              verb: 'empty',
            },
            { id: 0, label: '', kind: 'separator' },
            { id: 103, label: t('desktop.properties'), kind: 'item', verb: 'properties' },
          ]
        : [
            { id: 101, label: t('common.open'), kind: 'item', verb: 'open', isDefault: true },
            { id: 0, label: '', kind: 'separator' },
            { id: 104, label: t('desktop.rename'), kind: 'item', verb: 'rename' },
            { id: 105, label: t('desktop.delete'), kind: 'item', verb: 'delete' },
            { id: 0, label: '', kind: 'separator' },
            { id: 103, label: t('desktop.properties'), kind: 'item', verb: 'properties' },
          ],
    };
  }

  return {
    sessionId: -1,
    x,
    y,
    title: null,
    items: [
      {
        id: 0,
        label: t('desktop.view'),
        kind: 'submenu',
        verb: 'view',
        submenuKey: 'mock:view',
        children: [
          {
            id: 201,
            label: t('desktop.showIcons'),
            kind: 'item',
            verb: 'view-icons',
            checked: shell.settings.showDesktopIcons,
          },
          {
            id: 202,
            label: t('desktop.showWidgets'),
            kind: 'item',
            verb: 'view-widgets',
            checked: shell.settings.showDesktopWidgets,
          },
        ],
      },
      {
        id: 0,
        label: t('desktop.sortBy'),
        kind: 'submenu',
        verb: 'sort',
        submenuKey: 'mock:sort',
        children: [
          { id: 203, label: t('desktop.sortName'), kind: 'item', verb: 'sort' },
          { id: 204, label: t('desktop.sortKind'), kind: 'item', verb: 'sort' },
          { id: 205, label: t('desktop.sortDate'), kind: 'item', verb: 'sort' },
        ],
      },
      { id: 206, label: t('desktop.refresh'), kind: 'item', verb: 'refresh' },
      { id: 0, label: '', kind: 'separator' },
      {
        id: 0,
        label: t('desktop.new'),
        kind: 'submenu',
        verb: 'new',
        submenuKey: 'mock:new',
        children: [{ id: 207, label: t('desktop.folder'), kind: 'item' }],
      },
      { id: 0, label: '', kind: 'separator' },
      { id: 208, label: t('desktop.displaySettings'), kind: 'item' },
      { id: 209, label: t('desktop.personalize'), kind: 'item' },
    ],
  };
}

export function DesktopSurface({ shell }: DesktopSurfaceProps) {
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [renamingId, setRenamingId] = useState<string | null>(null);
  const [widgetGalleryOpen, setWidgetGalleryOpen] = useState(false);
  const [widgetBlockedRects, setWidgetBlockedRects] = useState<BlockedRect[]>([]);
  const [refreshBlinkActive, setRefreshBlinkActive] = useState(false);
  const [menuSession, setMenuSession] = useState<ShellMenuSession | null>(null);
  const [mockTargetItem, setMockTargetItem] = useState<DesktopItem | null>(null);
  const [marqueeRect, setMarqueeRect] = useState<{
    left: number;
    top: number;
    right: number;
    bottom: number;
  } | null>(null);
  const [externalDropSlot, setExternalDropSlot] = useState<{
    col: number;
    row: number;
    left: number;
    top: number;
    targetFolderPath?: string;
    targetKind?: 'folder' | 'recycle-bin';
  } | null>(null);

  const dragEnterDepthRef = useRef(0);

  const marqueeRef = useRef<{
    pointerId: number;
    startX: number;
    startY: number;
    active: boolean;
  } | null>(null);

  const dismissMenu = useCallback(() => {
    setMenuSession((prev) => {
      if (prev && prev.sessionId > 0) {
        sertachUIBridge.desktopCloseMenu(prev.sessionId);
      }
      return null;
    });
    setMockTargetItem(null);
  }, []);

  useEffect(() => {
    let blinkTimer: number | null = null;

    const triggerBlink = () => {
      setRefreshBlinkActive(false);
      window.requestAnimationFrame(() => {
        setRefreshBlinkActive(true);
        if (blinkTimer != null) window.clearTimeout(blinkTimer);
        blinkTimer = window.setTimeout(() => setRefreshBlinkActive(false), 210);
      });
    };

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        dismissMenu();
        setRenamingId(null);
        setSelectedIds([]);
        setWidgetGalleryOpen(false);
        return;
      }

      if (e.key === 'F5' && !widgetGalleryOpen && !renamingId) {
        const activeTag = (document.activeElement?.tagName ?? '').toLowerCase();
        if (activeTag !== 'input' && activeTag !== 'textarea') {
          e.preventDefault();
          sertachUIBridge.desktopRefresh();
        }
      }
    };
    const onBlur = () => {
      dismissMenu();
      marqueeRef.current = null;
      setMarqueeRect(null);
    };

    const unsubscribeRename = sertachUIBridge.onRenameRequest((path) => {
      const target = shell.desktopItems.find(
        (i) => i.path.toLowerCase() === path.toLowerCase()
      );
      if (target) {
        setSelectedIds([target.id]);
        setRenamingId(target.id);
      }
    });

    const unsubscribeMenu = sertachUIBridge.onDesktopMenuData((session) => {
      setMenuSession(session);
    });

    const unsubscribeSubmenu = sertachUIBridge.onDesktopSubmenuData(
      ({ sessionId, submenuKey, items }) => {
        setMenuSession((prev) => {
          if (!prev || prev.sessionId !== sessionId) return prev;
          return {
            ...prev,
            items: mergeSubmenuItems(prev.items, submenuKey, items),
          };
        });
      }
    );

    const unsubscribeGallery = sertachUIBridge.onOpenWidgetGallery(() => {
      setWidgetGalleryOpen(true);
    });

    const unsubscribeRefreshPulse = sertachUIBridge.onDesktopRefreshPulse(triggerBlink);

    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('blur', onBlur);
    return () => {
      if (blinkTimer != null) window.clearTimeout(blinkTimer);
      window.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('blur', onBlur);
      unsubscribeRename();
      unsubscribeMenu();
      unsubscribeSubmenu();
      unsubscribeGallery();
      unsubscribeRefreshPulse();
    };
  }, [dismissMenu, shell.desktopItems, widgetGalleryOpen, renamingId]);

  // Match Windows 11 Quick Settings (Wi-Fi) & Search panel theme directly
  const isLightPanel =
    shell.settings.theme === 'light' || Boolean(shell.system.systemUsesLightTheme);

  const handleInvoke = (sessionId: number, cmdId: number) => {
    if (sessionId > 0) {
      sertachUIBridge.desktopInvokeMenuCommand(sessionId, cmdId);
      setMenuSession(null);
      return;
    }

    // Browser preview mock dispatch
    if (mockTargetItem) {
      if (cmdId === 101) sertachUIBridge.desktopOpen(mockTargetItem.path);
      if (cmdId === 102) sertachUIBridge.desktopEmptyRecycleBin();
      if (cmdId === 104) setRenamingId(mockTargetItem.id);
      if (cmdId === 105) sertachUIBridge.desktopRecycle(mockTargetItem.path);
    } else {
      if (cmdId === 201) sertachUIBridge.desktopToggleIcons();
      if (cmdId === 202) sertachUIBridge.desktopToggleWidgets();
      if (cmdId === 203) sertachUIBridge.desktopSort('name');
      if (cmdId === 204) sertachUIBridge.desktopSort('kind');
      if (cmdId === 205) sertachUIBridge.desktopSort('date');
      if (cmdId === 206) sertachUIBridge.desktopRefresh();
      if (cmdId === 207) sertachUIBridge.desktopNewFolder();
      if (cmdId === 209) sertachUIBridge.desktopWallpaperSettings();
    }
    setMenuSession(null);
    setMockTargetItem(null);
  };

  const handleSelectionChange = useCallback(
    (ids: string[]) => {
      setSelectedIds((prev) => {
        if (prev.length === ids.length && prev.every((id, i) => id === ids[i])) {
          return prev;
        }
        return ids;
      });
      dismissMenu();
    },
    [dismissMenu]
  );

  const handleStartRename = useCallback(
    (id: string) => {
      dismissMenu();
      setRenamingId(id);
    },
    [dismissMenu]
  );

  const handleFinishRename = useCallback(() => {
    setRenamingId(null);
  }, []);

  const handleOpenItemMenu = useCallback(
    (item: DesktopItem, x: number, y: number) => {
      if (shell.isNativeHost) {
        sertachUIBridge.desktopRequestContextMenu(x, y, item.path);
        return;
      }
      setMockTargetItem(item);
      setMenuSession(buildMockDesktopMenu(sertachUIBridge.getState(), x, y, item));
    },
    [shell.isNativeHost]
  );

  const inverted = Boolean(shell.settings.invertedLayout);

  const resolveExternalDropSlot = useCallback(
    (clientX: number, clientY: number) => {
      const vw = window.innerWidth;
      const vh = window.innerHeight;
      const { maxCols, maxRows, edgeMarginX, marginTop } = computeDesktopGridMetrics(
        vw,
        vh,
        inverted
      );

      const rawCol = Math.floor((vw - edgeMarginX - clientX) / DESKTOP_CELL_W);
      const rawRow = Math.floor((clientY - marginTop) / DESKTOP_CELL_H);
      const col = Math.max(0, Math.min(maxCols - 1, rawCol));
      const row = Math.max(0, Math.min(maxRows - 1, rawRow));

      const left = vw - edgeMarginX - (col + 1) * DESKTOP_CELL_W;
      const top = marginTop + row * DESKTOP_CELL_H;

      let targetFolderPath: string | undefined;
      let targetKind: 'folder' | 'recycle-bin' | undefined;
      if (
        shell.settings.showDesktopIcons &&
        rawCol >= 0 &&
        rawCol < maxCols &&
        rawRow >= 0 &&
        rawRow < maxRows
      ) {
        const hit = shell.desktopItems.find((it) => {
          if (it.kind !== 'folder' && it.kind !== 'recycle-bin') return false;
          if (it.col == null || it.row == null) return false;
          const ic = Math.max(0, Math.min(maxCols - 1, it.col));
          const ir = Math.max(0, Math.min(maxRows - 1, it.row));
          return ic === rawCol && ir === rawRow;
        });
        if (hit) {
          targetFolderPath = hit.path;
          targetKind = hit.kind as 'folder' | 'recycle-bin';
        }
      }

      return { col, row, maxCols, maxRows, left, top, targetFolderPath, targetKind };
    },
    [inverted, shell.desktopItems, shell.settings.showDesktopIcons]
  );

  // Prevent Chromium/WebView2 from ever navigating away if a file is dropped anywhere on window
  useEffect(() => {
    const preventNav = (e: DragEvent) => {
      if (e.dataTransfer?.types?.includes('Files')) {
        e.preventDefault();
      }
    };
    window.addEventListener('dragover', preventNav);
    window.addEventListener('drop', preventNav);
    return () => {
      window.removeEventListener('dragover', preventNav);
      window.removeEventListener('drop', preventNav);
    };
  }, []);

  return (
    <div
      className="relative h-full w-full overflow-hidden bg-transparent select-none"
      onDragEnter={(e) => {
        if (!e.dataTransfer?.types?.includes('Files')) return;
        e.preventDefault();
        dragEnterDepthRef.current += 1;
        const slot = resolveExternalDropSlot(e.clientX, e.clientY);
        setExternalDropSlot(slot);
      }}
      onDragOver={(e) => {
        if (!e.dataTransfer?.types?.includes('Files')) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = e.ctrlKey ? 'copy' : e.altKey ? 'link' : 'move';
        const slot = resolveExternalDropSlot(e.clientX, e.clientY);
        setExternalDropSlot((prev) =>
          prev &&
          prev.col === slot.col &&
          prev.row === slot.row &&
          prev.targetFolderPath === slot.targetFolderPath
            ? prev
            : slot
        );
      }}
      onDragLeave={(e) => {
        if (!e.dataTransfer?.types?.includes('Files')) return;
        dragEnterDepthRef.current = Math.max(0, dragEnterDepthRef.current - 1);
        if (dragEnterDepthRef.current === 0) {
          setExternalDropSlot(null);
        }
      }}
      onDrop={(e) => {
        if (!e.dataTransfer?.types?.includes('Files')) return;
        e.preventDefault();
        e.stopPropagation();
        dragEnterDepthRef.current = 0;
        setExternalDropSlot(null);

        const files = Array.from(e.dataTransfer.files ?? []);
        if (files.length === 0) return;

        const slot = resolveExternalDropSlot(e.clientX, e.clientY);
        sertachUIBridge.desktopExternalDrop(files, {
          col: slot.col,
          row: slot.row,
          maxCols: slot.maxCols,
          maxRows: slot.maxRows,
          targetFolderPath: slot.targetFolderPath,
          ctrlKey: e.ctrlKey,
          shiftKey: e.shiftKey,
          altKey: e.altKey,
        });
      }}
      onPointerDown={(e) => {
        dismissMenu();
        setRenamingId(null);
        if (e.button !== 0) return;
        setSelectedIds([]);
        if (!shell.settings.showDesktopIcons) return;
        e.currentTarget.setPointerCapture(e.pointerId);
        marqueeRef.current = {
          pointerId: e.pointerId,
          startX: e.clientX,
          startY: e.clientY,
          active: false,
        };
      }}
      onPointerMove={(e) => {
        const m = marqueeRef.current;
        if (!m || m.pointerId !== e.pointerId) return;
        const dx = e.clientX - m.startX;
        const dy = e.clientY - m.startY;
        if (!m.active && Math.hypot(dx, dy) < 6) return;
        m.active = true;
        setMarqueeRect({
          left: Math.min(m.startX, e.clientX),
          top: Math.min(m.startY, e.clientY),
          right: Math.max(m.startX, e.clientX),
          bottom: Math.max(m.startY, e.clientY),
        });
      }}
      onPointerUp={(e) => {
        const m = marqueeRef.current;
        if (!m || m.pointerId !== e.pointerId) return;
        if (e.currentTarget.hasPointerCapture(e.pointerId)) {
          e.currentTarget.releasePointerCapture(e.pointerId);
        }
        marqueeRef.current = null;
        setMarqueeRect(null);
      }}
      onPointerCancel={(e) => {
        const m = marqueeRef.current;
        if (!m || m.pointerId !== e.pointerId) return;
        marqueeRef.current = null;
        setMarqueeRect(null);
      }}
      onContextMenu={(e) => {
        e.preventDefault();
        setSelectedIds([]);
        if (shell.isNativeHost) {
          sertachUIBridge.desktopRequestContextMenu(e.clientX, e.clientY);
          return;
        }
        setMockTargetItem(null);
        setMenuSession(buildMockDesktopMenu(shell, e.clientX, e.clientY));
      }}
    >
      {/* Top-Left macOS Widget Cluster */}
      {shell.settings.showDesktopWidgets && (
        <MacWidgets
          system={shell.system}
          settings={shell.settings}
          timer={shell.timer}
          media={shell.media}
          photoDataUrls={shell.widgetPhotoDataUrls}
          desktopItems={shell.settings.showDesktopIcons ? shell.desktopItems : []}
          inverted={inverted}
          locale={shell.locale}
          galleryOpen={widgetGalleryOpen}
          onCloseGallery={() => setWidgetGalleryOpen(false)}
          onWidgetRectsChange={setWidgetBlockedRects}
        />
      )}

      {/* Right-to-Left macOS Desktop Icons with collision-free snap, widget reflow & +N overflow stack */}
      {shell.settings.showDesktopIcons && (
        <DesktopIconGrid
          items={shell.desktopItems}
          inverted={inverted}
          selectedIds={selectedIds}
          renamingId={renamingId}
          marqueeRect={marqueeRect}
          blockedRects={shell.settings.showDesktopWidgets ? widgetBlockedRects : []}
          refreshing={refreshBlinkActive}
          locale={shell.locale}
          onSelectionChange={handleSelectionChange}
          onStartRename={handleStartRename}
          onFinishRename={handleFinishRename}
          onOpenItemMenu={handleOpenItemMenu}
        />
      )}

      {/* External OS File/Folder Drop Target Highlight */}
      {externalDropSlot && (
        <div
          aria-hidden="true"
          style={{
            transform: `translate3d(${externalDropSlot.left}px, ${externalDropSlot.top}px, 0)`,
            width: DESKTOP_CELL_W,
            height: DESKTOP_CELL_H,
          }}
          className={`pointer-events-none absolute top-0 left-0 z-25 rounded-[14px] border-2 transition-transform duration-100 ease-out ${
            externalDropSlot.targetKind === 'recycle-bin'
              ? 'border-rose-400/90 bg-rose-500/20 shadow-[0_0_20px_rgba(244,63,94,0.28)]'
              : externalDropSlot.targetKind === 'folder'
                ? 'border-sky-300/95 bg-sky-400/22 shadow-[0_0_20px_rgba(56,189,248,0.32)]'
                : 'border-dashed border-sky-300/85 bg-white/14 shadow-[inset_0_0_0_1px_rgba(255,255,255,0.25)] backdrop-blur-xs'
          }`}
        />
      )}

      {/* Rubber-band Marquee Selection Box */}
      {marqueeRect && (
        <div
          aria-hidden="true"
          style={{
            transform: `translate3d(${marqueeRect.left}px, ${marqueeRect.top}px, 0)`,
            width: Math.max(1, marqueeRect.right - marqueeRect.left),
            height: Math.max(1, marqueeRect.bottom - marqueeRect.top),
          }}
          className="pointer-events-none absolute top-0 left-0 z-30 rounded-[4px] border border-sky-400/80 bg-sky-500/18 shadow-[0_0_12px_rgba(56,189,248,0.16)]"
        />
      )}

      {/* Custom Windows 11 Acrylic Cascading Context Menu populated with live Windows Shell items */}
      <AnimatePresence>
        {menuSession && (
          <DesktopContextMenu
            key={menuSession.sessionId}
            session={menuSession}
            isLight={isLightPanel}
            inverted={inverted}
            onExpandSubmenu={(sid, key) => {
              if (sid > 0) sertachUIBridge.desktopExpandSubmenu(sid, key);
            }}
            onInvoke={handleInvoke}
            onClose={dismissMenu}
          />
        )}
      </AnimatePresence>
    </div>
  );
}
