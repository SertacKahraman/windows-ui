import { useEffect, useRef, useState, type PointerEvent } from 'react';
import { AnimatePresence } from 'framer-motion';
import type { DockApp, IconStyleMode, UiLocaleBundle } from '../../bridge/types';
import { harmonyBridge } from '../../bridge/harmonyBridge';
import { tr } from '../../i18n/i18n';
import { DockContextMenu } from './DockContextMenu';
import { DockItem } from './DockItem';

const SLOT_STEP_PX = 49; // 40px icon + 9px gap
const DRAG_THRESHOLD_PX = 6;

interface DragSession {
  appId: string;
  isPinned: boolean;
  fromIndex: number;
  pointerId: number;
  startX: number;
  startY: number;
  originCenterX: number;
  minDeltaX: number;
  maxDeltaX: number;
  pinnedCentersX: number[];
  pinnedRightEdgeX: number;
  pinnedIdsSnapshot: string[];
  capturedElement: HTMLButtonElement | null;
  active: boolean;
  deltaX: number;
  targetIndex: number | null;
}

interface ActiveDragVisual {
  appId: string;
  isPinned: boolean;
  fromIndex: number;
  deltaX: number;
  targetIndex: number | null;
}

interface CenterDockProps {
  apps: DockApp[];
  dayOfMonth: number;
  theme: 'dark' | 'light';
  iconStyle: IconStyleMode;
  isNativeHost: boolean;
  inverted?: boolean;
  magnification?: boolean;
  locale?: UiLocaleBundle;
}

export function CenterDock({
  apps,
  dayOfMonth,
  theme,
  iconStyle,
  isNativeHost,
  inverted = false,
  magnification = true,
  locale,
}: CenterDockProps) {
  const [hoveredIndex, setHoveredIndex] = useState<number | null>(null);
  const [menuState, setMenuState] = useState<{
    appId: string;
    anchorX: number;
  } | null>(null);
  const [dragVisual, setDragVisual] = useState<ActiveDragVisual | null>(null);

  const pinnedSlotRefs = useRef<Map<string, HTMLDivElement>>(new Map());
  const dragRef = useRef<DragSession | null>(null);
  const rafRef = useRef<number | null>(null);
  const suppressClickRef = useRef(false);

  const pinnedApps = apps.filter((a) => a.pinned);
  const runningOnlyApps = apps.filter((a) => !a.pinned && a.running);
  const isDark = theme === 'dark';

  const applyDragClientX = (clientX: number) => {
    const d = dragRef.current;
    if (!d) return;

    const rawDeltaX = clientX - d.startX;
    if (!d.active) {
      if (Math.abs(rawDeltaX) < DRAG_THRESHOLD_PX) return;
      d.active = true;
      setHoveredIndex(null);
      if (isNativeHost) {
        harmonyBridge.hideNativeTooltip();
        harmonyBridge.dockDragStart();
      }
    }

    // Clamp visual travel cleanly inside the Dock reorder corridor so the icon never clips off the Dock HWND
    const clampedDeltaX = Math.max(d.minDeltaX, Math.min(d.maxDeltaX, rawDeltaX));
    const dragCenterX = d.originCenterX + clampedDeltaX;
    let nextTarget: number | null = null;

    if (d.isPinned) {
      const count = d.pinnedCentersX.length;
      if (count > 0) {
        let idx = 0;
        for (let i = 0; i < count; i++) {
          if (dragCenterX > d.pinnedCentersX[i]) idx = i + 1;
        }
        // Adjust insertion cursor to final target slot index in [0..count-1]
        if (idx > d.fromIndex) idx -= 1;
        nextTarget = Math.max(0, Math.min(count - 1, idx));
      } else {
        nextTarget = d.fromIndex;
      }
    } else {
      // Unpinned running app dragged left onto the pinned section -> auto-pin at drop slot
      if (d.pinnedCentersX.length === 0 || dragCenterX <= d.pinnedRightEdgeX + 26) {
        let idx = 0;
        for (let i = 0; i < d.pinnedCentersX.length; i++) {
          if (dragCenterX > d.pinnedCentersX[i]) idx = i + 1;
        }
        nextTarget = Math.max(0, Math.min(d.pinnedCentersX.length, idx));
      } else {
        nextTarget = null;
      }
    }

    d.deltaX = clampedDeltaX;
    d.targetIndex = nextTarget;

    if (rafRef.current === null) {
      rafRef.current = window.requestAnimationFrame(() => {
        rafRef.current = null;
        const cur = dragRef.current;
        if (!cur || !cur.active) return;
        setDragVisual({
          appId: cur.appId,
          isPinned: cur.isPinned,
          fromIndex: cur.fromIndex,
          deltaX: cur.deltaX,
          targetIndex: cur.targetIndex,
        });
      });
    }
  };

  const endActiveDrag = (cancelled: boolean, pointerMovedFar = false) => {
    const d = dragRef.current;
    if (!d) return;

    const { appId, isPinned, fromIndex, targetIndex, pinnedIdsSnapshot, capturedElement, pointerId } =
      d;
    const wasActive = d.active;
    dragRef.current = null;

    if (rafRef.current !== null) {
      window.cancelAnimationFrame(rafRef.current);
      rafRef.current = null;
    }
    setDragVisual(null);

    if (capturedElement) {
      try {
        if (capturedElement.hasPointerCapture(pointerId)) {
          capturedElement.releasePointerCapture(pointerId);
        }
      } catch {
        // Ignore release errors
      }
    }

    if (wasActive && isNativeHost) {
      harmonyBridge.dockDragEnd();
    }

    if (wasActive || pointerMovedFar) {
      suppressClickRef.current = true;
      window.setTimeout(() => {
        suppressClickRef.current = false;
      }, 60);
    }

    if (!wasActive || cancelled || targetIndex === null) return;

    if (isPinned) {
      if (targetIndex !== fromIndex) {
        const ordered = [...pinnedIdsSnapshot];
        const [moved] = ordered.splice(fromIndex, 1);
        if (moved) {
          ordered.splice(targetIndex, 0, moved);
          harmonyBridge.reorderPinnedApps(ordered);
        }
      }
    } else {
      harmonyBridge.pinAppAt(appId, targetIndex);
    }
  };

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && dragRef.current) {
        endActiveDrag(true);
      }
    };
    const onWindowPointerUp = () => {
      if (dragRef.current) {
        endActiveDrag(false);
      }
    };
    const unsubMove = harmonyBridge.onDockExternalDragMove((localX) => {
      if (dragRef.current?.active) {
        applyDragClientX(localX);
      }
    });
    const unsubEnd = harmonyBridge.onDockExternalDragEnd(() => {
      if (dragRef.current) {
        endActiveDrag(false);
      }
    });

    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('pointerup', onWindowPointerUp);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('pointerup', onWindowPointerUp);
      unsubMove();
      unsubEnd();
      if (rafRef.current !== null) window.cancelAnimationFrame(rafRef.current);
    };
  }, [isNativeHost]);

  const activeMenuApp = menuState
    ? apps.find((a) => a.id === menuState.appId) ?? null
    : null;

  const getDistance = (idx: number) =>
    dragVisual !== null || hoveredIndex === null
      ? null
      : Math.abs(hoveredIndex - idx);

  const openContextMenu = (appId: string, anchorX: number) => {
    if (dragVisual !== null) return;
    if (isNativeHost) {
      harmonyBridge.openNativeDockMenu(appId, anchorX);
      return;
    }
    setMenuState({ appId, anchorX });
  };

  const beginDragCandidate = (
    event: PointerEvent<HTMLButtonElement>,
    app: DockApp,
    isPinned: boolean,
    index: number
  ) => {
    if (event.button !== 0) return;

    const pinnedCentersX: number[] = [];
    let pinnedRightEdgeX = 0;
    for (const p of pinnedApps) {
      const el = pinnedSlotRefs.current.get(p.id);
      if (el) {
        const rc = el.getBoundingClientRect();
        pinnedCentersX.push(rc.left + rc.width / 2);
        pinnedRightEdgeX = Math.max(pinnedRightEdgeX, rc.right);
      }
    }

    const originRect = event.currentTarget.getBoundingClientRect();
    const originCenterX = originRect.left + originRect.width / 2;

    const minCenter =
      pinnedCentersX.length > 0 ? pinnedCentersX[0] - 8 : originCenterX - 32;
    const maxCenter = isPinned
      ? pinnedCentersX.length > 0
        ? pinnedCentersX[pinnedCentersX.length - 1] + 8
        : originCenterX + 32
      : originCenterX + 12;

    try {
      event.currentTarget.setPointerCapture(event.pointerId);
    } catch {
      // Ignore capture failure; C# fallback tracks cursor globally once active
    }

    dragRef.current = {
      appId: app.id,
      isPinned,
      fromIndex: index,
      pointerId: event.pointerId,
      startX: event.clientX,
      startY: event.clientY,
      originCenterX,
      minDeltaX: Math.min(0, minCenter - originCenterX),
      maxDeltaX: Math.max(0, maxCenter - originCenterX),
      pinnedCentersX,
      pinnedRightEdgeX,
      pinnedIdsSnapshot: pinnedApps.map((a) => a.id),
      capturedElement: event.currentTarget,
      active: false,
      deltaX: 0,
      targetIndex: isPinned ? index : null,
    };
  };

  const updateDragMove = (event: PointerEvent<HTMLButtonElement>) => {
    const d = dragRef.current;
    if (!d || d.pointerId !== event.pointerId) return;

    // Safety guard: if LMB was already released outside Dock, finalize immediately instead of freezing
    if ((event.buttons & 1) === 0) {
      endActiveDrag(false);
      return;
    }

    applyDragClientX(event.clientX);
  };

  const finishDrag = (event: PointerEvent<HTMLButtonElement>, cancelled: boolean) => {
    const d = dragRef.current;
    if (!d || d.pointerId !== event.pointerId) return;
    const movedFar = Math.hypot(event.clientX - d.startX, event.clientY - d.startY) > 12;
    endActiveDrag(cancelled, movedFar);
  };

  const handleLostPointerCapture = (event: PointerEvent<HTMLButtonElement>) => {
    const d = dragRef.current;
    if (!d || d.pointerId !== event.pointerId) return;
    // If drag hasn't started yet (or running in browser preview), clear cleanly;
    // in native host while active, C#'s 60fps global cursor tracker keeps it alive and commits on LMB release.
    if (!d.active || !isNativeHost) {
      endActiveDrag(true);
    }
  };

  const handleActivate = (appId: string) => {
    if (suppressClickRef.current || dragVisual !== null) return;
    harmonyBridge.activateApp(appId);
  };

  const computePinnedShiftX = (slotIndex: number): number => {
    if (!dragVisual) return 0;
    if (dragVisual.isPinned) {
      const { fromIndex, targetIndex } = dragVisual;
      if (targetIndex === null || slotIndex === fromIndex) return 0;
      if (fromIndex < targetIndex && slotIndex > fromIndex && slotIndex <= targetIndex) {
        return -SLOT_STEP_PX;
      }
      if (fromIndex > targetIndex && slotIndex >= targetIndex && slotIndex < fromIndex) {
        return SLOT_STEP_PX;
      }
      return 0;
    }

    // Unpinned running app hovering over pinned area -> gentle symmetric parting
    if (dragVisual.targetIndex !== null) {
      return slotIndex >= dragVisual.targetIndex ? 7 : -7;
    }
    return 0;
  };

  return (
    <>
      <nav
        aria-label={tr(locale, 'dock.ariaNav')}
        className={`flex items-center justify-center gap-[9px] px-2 ${
          inverted ? 'pb-[4px]' : 'pt-[4px]'
        }`}
        onMouseLeave={() => {
          setHoveredIndex(null);
          if (isNativeHost && dragVisual === null) harmonyBridge.hideNativeTooltip();
        }}
      >
        {/* Fixed leftmost Windows 11 Start / Apps button (never draggable) */}
        <DockItem
          label={tr(locale, 'dock.start')}
          glyphId="app-drawer"
          iconStyle={iconStyle}
          isNativeHost={isNativeHost}
          inverted={inverted}
          magnification={magnification}
          suppressTooltip={dragVisual !== null}
          theme={theme}
          distanceFromHover={getDistance(0)}
          isHovered={hoveredIndex === 0}
          onHoverStart={() => setHoveredIndex(0)}
          onHoverEnd={() => setHoveredIndex((cur) => (cur === 0 ? null : cur))}
          onClick={() => harmonyBridge.triggerAction('app-drawer')}
        />

        {/* Pinned apps (horizontally reorderable via pointer-capture drag) */}
        {pinnedApps.map((app, i) => {
          const itemIdx = i + 1;
          const isThisDragged = dragVisual?.appId === app.id;
          const showInsertBefore =
            dragVisual !== null && !dragVisual.isPinned && dragVisual.targetIndex === i;
          const showInsertAfter =
            dragVisual !== null &&
            !dragVisual.isPinned &&
            i === pinnedApps.length - 1 &&
            dragVisual.targetIndex === pinnedApps.length;

          return (
            <div
              key={app.id}
              ref={(el) => {
                if (el) pinnedSlotRefs.current.set(app.id, el);
                else pinnedSlotRefs.current.delete(app.id);
              }}
              className="relative flex items-center"
            >
              {showInsertBefore && (
                <span
                  aria-hidden="true"
                  className="pointer-events-none absolute -left-[6px] top-1/2 z-20 h-[28px] w-[3px] -translate-y-1/2 rounded-full bg-sky-400 shadow-[0_0_8px_rgba(56,189,248,0.85)]"
                />
              )}
              <DockItem
                appId={app.id}
                label={app.name}
                windowTitle={app.running ? app.windowTitle : undefined}
                windowCount={app.windowCount}
                glyphId={app.glyphId}
                iconDataUrl={app.iconDataUrl}
                iconAccentHex={app.iconAccentHex}
                iconFullBleed={app.iconFullBleed}
                iconLightMono={app.iconLightMono}
                iconStyle={iconStyle}
                isNativeHost={isNativeHost}
                inverted={inverted}
                magnification={magnification}
                dayOfMonth={dayOfMonth}
                running={app.running}
                focused={app.focused}
                minimized={app.minimized}
                badgeCount={app.badgeCount}
                theme={theme}
                distanceFromHover={getDistance(itemIdx)}
                isHovered={hoveredIndex === itemIdx}
                isDragging={isThisDragged}
                dragOffsetX={isThisDragged ? dragVisual.deltaX : 0}
                shiftX={computePinnedShiftX(i)}
                suppressTooltip={dragVisual !== null}
                onHoverStart={() => setHoveredIndex(itemIdx)}
                onHoverEnd={() =>
                  setHoveredIndex((cur) => (cur === itemIdx ? null : cur))
                }
                onClick={() => handleActivate(app.id)}
                onContextMenu={(event) => {
                  event.preventDefault();
                  const rect = event.currentTarget.getBoundingClientRect();
                  openContextMenu(app.id, rect.left + rect.width / 2);
                }}
                onPointerDown={(e) => beginDragCandidate(e, app, true, i)}
                onPointerMove={updateDragMove}
                onPointerUp={(e) => finishDrag(e, false)}
                onPointerCancel={(e) => finishDrag(e, true)}
                onLostPointerCapture={handleLostPointerCapture}
              />
              {showInsertAfter && (
                <span
                  aria-hidden="true"
                  className="pointer-events-none absolute -right-[6px] top-1/2 z-20 h-[28px] w-[3px] -translate-y-1/2 rounded-full bg-sky-400 shadow-[0_0_8px_rgba(56,189,248,0.85)]"
                />
              )}
            </div>
          );
        })}

        {/* Hairline separator before unpinned running Windows apps */}
        {runningOnlyApps.length > 0 && (
          <div
            aria-hidden="true"
            className={`mx-1.5 mb-1 h-[24px] w-px rounded-full ${
              isDark ? 'bg-white/22' : 'bg-slate-900/18'
            }`}
          />
        )}

        {/* Unpinned currently running apps (drag left onto pinned section to pin at chosen slot!) */}
        {runningOnlyApps.map((app, i) => {
          const itemIdx = pinnedApps.length + 1 + i;
          const isThisDragged = dragVisual?.appId === app.id;
          return (
            <DockItem
              key={app.id}
              appId={app.id}
              label={app.name}
              windowTitle={app.windowTitle}
              windowCount={app.windowCount}
              glyphId={app.glyphId}
              iconDataUrl={app.iconDataUrl}
              iconAccentHex={app.iconAccentHex}
              iconFullBleed={app.iconFullBleed}
              iconLightMono={app.iconLightMono}
              iconStyle={iconStyle}
              isNativeHost={isNativeHost}
              inverted={inverted}
              magnification={magnification}
              dayOfMonth={dayOfMonth}
              running={app.running}
              focused={app.focused}
              minimized={app.minimized}
              badgeCount={app.badgeCount}
              theme={theme}
              distanceFromHover={getDistance(itemIdx)}
              isHovered={hoveredIndex === itemIdx}
              isDragging={isThisDragged}
              dragOffsetX={isThisDragged ? dragVisual.deltaX : 0}
              suppressTooltip={dragVisual !== null}
              onHoverStart={() => setHoveredIndex(itemIdx)}
              onHoverEnd={() =>
                setHoveredIndex((cur) => (cur === itemIdx ? null : cur))
              }
              onClick={() => handleActivate(app.id)}
              onContextMenu={(event) => {
                event.preventDefault();
                const rect = event.currentTarget.getBoundingClientRect();
                openContextMenu(app.id, rect.left + rect.width / 2);
              }}
              onPointerDown={(e) => beginDragCandidate(e, app, false, i)}
              onPointerMove={updateDragMove}
              onPointerUp={(e) => finishDrag(e, false)}
              onPointerCancel={(e) => finishDrag(e, true)}
              onLostPointerCapture={handleLostPointerCapture}
            />
          );
        })}
      </nav>

      {/* Browser preview fallback context menu (native host uses Win32 FlyoutMenuWindow) */}
      <AnimatePresence>
        {!isNativeHost && activeMenuApp && menuState && (
          <DockContextMenu
            app={activeMenuApp}
            anchorX={menuState.anchorX}
            theme={theme}
            onClose={() => setMenuState(null)}
          />
        )}
      </AnimatePresence>
    </>
  );
}
