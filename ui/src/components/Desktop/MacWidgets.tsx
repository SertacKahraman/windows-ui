import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { X } from 'lucide-react';
import { sertachUIBridge } from '../../bridge/sertachUIBridge';
import type {
  DesktopItem,
  MediaSessionInfo,
  ShellSettings,
  SystemStatus,
  TimerState,
  UiLocaleBundle,
  WidgetPosition,
} from '../../bridge/types';
import { tr } from '../../i18n/i18n';
import {
  computePlacedDesktopItems,
  DESKTOP_CELL_H,
  DESKTOP_CELL_W,
  type BlockedRect,
} from './DesktopIconGrid';
import {
  AnalogClockWidget,
  CountdownWidget,
  FlipClockWidget,
  WordClockWidget,
  WorldClockWidget,
  YearProgressWidget,
} from './widgets/TimeWidgets';
import {
  CalendarWidget,
  SunMoonWidget,
  TodayDateWidget,
  WeatherForecastWidget,
  WeatherWidget,
} from './widgets/WeatherCalendarWidgets';
import {
  BatteryPowerWidget,
  NetworkSpeedWidget,
  QuickControlsWidget,
  StorageWidget,
  SystemGraphsWidget,
} from './widgets/SystemWidgets';
import {
  CalculatorWidget,
  CurrencyWidget,
  HabitTrackerWidget,
  StickyNoteWidget,
  TasksNotesWidget,
  TimerWidget,
} from './widgets/ProductivityWidgets';
import { NowPlayingWidget, PhotoFrameWidget } from './widgets/MediaLifestyleWidgets';
import {
  clampWidgetPosition,
  computeWidgetLayout,
  DEFAULT_ACTIVE_WIDGETS,
  findOpenWidgetPosition,
  resolveSmartWidgetSnap,
  WIDGET_MAP,
  type LayoutObstacle,
  type SnapGuide,
  type WidgetId,
} from './widgets/widgetRegistry';
import { WidgetGalleryModal } from './widgets/WidgetGalleryModal';

interface ActiveDragPreview {
  id: WidgetId;
  width: number;
  height: number;
  x: number;
  y: number;
  guides: SnapGuide[];
  valid: boolean;
}

function DraggableWidget({
  id,
  width,
  height,
  x,
  y,
  boundsW,
  boundsH,
  inverted,
  otherObstacles,
  locale,
  onDragPreviewChange,
  onCommitPosition,
  children,
}: {
  id: WidgetId;
  width: number;
  height: number;
  x: number;
  y: number;
  boundsW: number;
  boundsH: number;
  inverted: boolean;
  otherObstacles: LayoutObstacle[];
  locale?: UiLocaleBundle;
  onDragPreviewChange: (preview: ActiveDragPreview | null) => void;
  onCommitPosition: (id: WidgetId, x: number, y: number) => void;
  children: React.ReactNode;
}) {
  const [dragOffset, setDragOffset] = useState<WidgetPosition | null>(null);
  const dragRef = useRef<{
    pointerId: number;
    startClientX: number;
    startClientY: number;
    originX: number;
    originY: number;
    active: boolean;
  } | null>(null);

  const displayPos = dragOffset ?? { x, y };
  const isDragging = dragOffset !== null;

  const handlePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    if (e.button !== 0) return;
    e.stopPropagation();

    const target = e.target as HTMLElement | null;
    if (target?.closest('button, input, textarea, [data-no-drag="true"]')) {
      return;
    }

    try {
      e.currentTarget.setPointerCapture(e.pointerId);
    } catch {
      // Ignore capture errors
    }

    dragRef.current = {
      pointerId: e.pointerId,
      startClientX: e.clientX,
      startClientY: e.clientY,
      originX: x,
      originY: y,
      active: false,
    };
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    const st = dragRef.current;
    if (!st || st.pointerId !== e.pointerId) return;

    const dx = e.clientX - st.startClientX;
    const dy = e.clientY - st.startClientY;

    if (!st.active) {
      if (Math.hypot(dx, dy) < 5) return;
      st.active = true;
    }

    const rawPos = clampWidgetPosition(
      { x: st.originX + dx, y: st.originY + dy },
      width,
      height,
      boundsW,
      boundsH,
      inverted
    );
    setDragOffset(rawPos);

    const snap = resolveSmartWidgetSnap(
      rawPos,
      width,
      height,
      otherObstacles,
      boundsW,
      boundsH,
      inverted
    );
    onDragPreviewChange({
      id,
      width,
      height,
      x: snap.x,
      y: snap.y,
      guides: snap.guides,
      valid: snap.valid,
    });
  };

  const finishDrag = (e: React.PointerEvent<HTMLDivElement>, cancelled: boolean) => {
    const st = dragRef.current;
    if (!st || st.pointerId !== e.pointerId) return;
    dragRef.current = null;
    onDragPreviewChange(null);

    if (st.active && !cancelled) {
      const dx = e.clientX - st.startClientX;
      const dy = e.clientY - st.startClientY;
      const snapped = resolveSmartWidgetSnap(
        { x: st.originX + dx, y: st.originY + dy },
        width,
        height,
        otherObstacles,
        boundsW,
        boundsH,
        inverted
      );
      setDragOffset(null);
      if (snapped.valid) {
        onCommitPosition(id, snapped.x, snapped.y);
        sertachUIBridge.widgetMove(id, snapped.x, snapped.y);
      }
      return;
    }

    setDragOffset(null);
  };

  return (
    <div
      style={{
        transform: `translate3d(${displayPos.x}px, ${displayPos.y}px, 0)`,
        width,
        height,
      }}
      onPointerDown={handlePointerDown}
      onPointerMove={handlePointerMove}
      onPointerUp={(e) => finishDrag(e, false)}
      onPointerCancel={(e) => finishDrag(e, true)}
      onContextMenu={(e) => e.stopPropagation()}
      className={`group/wrap pointer-events-auto absolute top-0 left-0 select-none ${
        isDragging
          ? 'z-30 cursor-grabbing scale-[1.02] transition-transform duration-75'
          : 'z-10 cursor-grab transition-transform duration-150 ease-out'
      }`}
    >
      {children}

      {/* Hover-only quick remove pill in top-left corner */}
      <button
        type="button"
        onClick={() => sertachUIBridge.widgetHide(id)}
        title={tr(locale, 'widgetLib.remove')}
        aria-label={tr(locale, 'widgetLib.remove')}
        className="absolute -top-1.5 -left-1.5 z-40 flex h-5 w-5 items-center justify-center rounded-full bg-[#1F2129] text-white/85 opacity-0 shadow-md ring-1 ring-white/18 transition-opacity duration-150 group-hover/wrap:opacity-100 hover:bg-rose-500 hover:text-white"
      >
        <X className="h-3 w-3" />
      </button>
    </div>
  );
}

export function MacWidgets({
  system,
  settings,
  timer,
  media,
  photoDataUrls,
  desktopItems = [],
  inverted = false,
  locale,
  galleryOpen,
  onCloseGallery,
  onWidgetRectsChange,
}: {
  system: SystemStatus;
  settings: ShellSettings;
  timer?: TimerState;
  media?: MediaSessionInfo;
  photoDataUrls?: string[];
  desktopItems?: DesktopItem[];
  inverted?: boolean;
  locale?: UiLocaleBundle;
  galleryOpen: boolean;
  onCloseGallery: () => void;
  onWidgetRectsChange?: (rects: BlockedRect[]) => void;
}) {
  const [viewport, setViewport] = useState(() => ({
    w: typeof window !== 'undefined' ? window.innerWidth : 1920,
    h: typeof window !== 'undefined' ? window.innerHeight : 1080,
  }));
  const [activeDragPreview, setActiveDragPreview] = useState<ActiveDragPreview | null>(null);
  const [pendingPositions, setPendingPositions] = useState<Record<string, WidgetPosition>>({});
  const lastRectsKeyRef = useRef<string>('');

  useEffect(() => {
    setPendingPositions({});
  }, [settings.widgetPositions]);

  useEffect(() => {
    const onResize = () => setViewport({ w: window.innerWidth, h: window.innerHeight });
    window.addEventListener('resize', onResize);
    return () => window.removeEventListener('resize', onResize);
  }, []);

  const activeWidgetIds = useMemo(() => {
    const raw =
      settings.activeWidgets && settings.activeWidgets.length >= 0
        ? settings.activeWidgets
        : DEFAULT_ACTIVE_WIDGETS;
    return raw.filter((id): id is WidgetId => id in WIDGET_MAP);
  }, [settings.activeWidgets]);

  const weatherUnit = settings.weatherUnit === 'f' ? 'f' : 'c';
  const photos = photoDataUrls ?? [];

  const initialIconObstacles = useMemo<LayoutObstacle[]>(
    () =>
      computePlacedDesktopItems(desktopItems, viewport.w, viewport.h, inverted).map((p) => ({
        x: p.left,
        y: p.top,
        width: DESKTOP_CELL_W,
        height: DESKTOP_CELL_H,
        kind: 'icon' as const,
      })),
    [desktopItems, viewport.w, viewport.h, inverted]
  );

  // Compute collision-free coordinates for every active widget
  const layoutList = useMemo(() => {
    const saved = { ...(settings.widgetPositions ?? {}), ...pendingPositions };
    return computeWidgetLayout(
      activeWidgetIds,
      saved,
      viewport.w,
      viewport.h,
      inverted,
      initialIconObstacles
    );
  }, [activeWidgetIds, settings.widgetPositions, pendingPositions, inverted, viewport.w, viewport.h, initialIconObstacles]);

  // Live on-screen icon positions AFTER reflowing around active widgets
  const iconObstacles = useMemo<LayoutObstacle[]>(
    () =>
      computePlacedDesktopItems(desktopItems, viewport.w, viewport.h, inverted, layoutList).map((p) => ({
        x: p.left,
        y: p.top,
        width: DESKTOP_CELL_W,
        height: DESKTOP_CELL_H,
        kind: 'icon' as const,
      })),
    [desktopItems, viewport.w, viewport.h, inverted, layoutList]
  );

  // Notify DesktopSurface whenever active widget bounding boxes change so icons reflow cleanly
  useEffect(() => {
    if (!onWidgetRectsChange) return;
    const key = layoutList.map((r) => `${r.id}:${r.x},${r.y},${r.width},${r.height}`).join('|');
    if (key === lastRectsKeyRef.current) return;
    lastRectsKeyRef.current = key;
    onWidgetRectsChange(layoutList.map(({ x, y, width, height }) => ({ x, y, width, height })));
  }, [layoutList, onWidgetRectsChange]);

  const canFitWidget = useCallback(
    (id: WidgetId) =>
      findOpenWidgetPosition(id, layoutList, viewport.w, viewport.h, inverted, iconObstacles) !== null,
    [layoutList, viewport.w, viewport.h, inverted, iconObstacles]
  );

  const handleCommitPosition = (id: WidgetId, x: number, y: number) => {
    setPendingPositions((prev) => ({ ...prev, [id]: { x, y } }));
  };

  const renderWidgetBody = (id: WidgetId) => {
    switch (id) {
      case 'calendar':
        return <CalendarWidget locale={locale} />;
      case 'today-date':
        return <TodayDateWidget locale={locale} />;
      case 'weather':
        return <WeatherWidget unit={weatherUnit} locale={locale} />;
      case 'weather-forecast':
        return <WeatherForecastWidget unit={weatherUnit} locale={locale} />;
      case 'sun-moon':
        return <SunMoonWidget locale={locale} />;
      case 'flip-clock':
        return <FlipClockWidget locale={locale} />;
      case 'analog-clock':
        return <AnalogClockWidget locale={locale} />;
      case 'word-clock':
        return <WordClockWidget locale={locale} />;
      case 'world-clock':
        return <WorldClockWidget locale={locale} />;
      case 'year-progress':
        return <YearProgressWidget locale={locale} />;
      case 'countdown':
        return <CountdownWidget locale={locale} />;
      case 'system-graphs':
        return <SystemGraphsWidget system={system} locale={locale} />;
      case 'battery-power':
        return <BatteryPowerWidget system={system} locale={locale} />;
      case 'network-speed':
        return <NetworkSpeedWidget system={system} locale={locale} />;
      case 'storage':
        return <StorageWidget system={system} locale={locale} />;
      case 'quick-controls':
        return <QuickControlsWidget system={system} locale={locale} />;
      case 'tasks-notes':
        return <TasksNotesWidget locale={locale} />;
      case 'sticky-note':
        return <StickyNoteWidget locale={locale} />;
      case 'timer':
        return <TimerWidget timer={timer} locale={locale} />;
      case 'habit-tracker':
        return <HabitTrackerWidget locale={locale} />;
      case 'calculator':
        return <CalculatorWidget locale={locale} />;
      case 'currency':
        return <CurrencyWidget locale={locale} />;
      case 'now-playing':
        return <NowPlayingWidget media={media} locale={locale} />;
      case 'photo-frame':
        return <PhotoFrameWidget photos={photos} locale={locale} />;
    }
  };

  return (
    <>
      <aside
        aria-label={tr(locale, 'widgets.asideAria')}
        className="pointer-events-none fixed inset-0 z-10 overflow-hidden"
      >
        {/* Live Magnetic Snap Landing Silhouette & Hairline Alignment Guides */}
        {activeDragPreview && (
          <>
            <div
              aria-hidden="true"
              style={{
                transform: `translate3d(${activeDragPreview.x}px, ${activeDragPreview.y}px, 0)`,
                width: activeDragPreview.width,
                height: activeDragPreview.height,
              }}
              className={`pointer-events-none absolute top-0 left-0 z-5 rounded-[26px] border border-dashed backdrop-blur-xs transition-transform duration-100 ease-out ${
                activeDragPreview.valid
                  ? 'border-white/45 bg-white/10 shadow-[inset_0_0_0_1px_rgba(255,255,255,0.22),0_12px_28px_rgba(0,0,0,0.22)]'
                  : 'border-rose-400/75 bg-rose-500/14 shadow-[inset_0_0_0_1px_rgba(251,113,133,0.32),0_12px_28px_rgba(0,0,0,0.28)]'
              }`}
            />
            {activeDragPreview.guides.map((g, idx) =>
              g.axis === 'x' ? (
                <div
                  key={`gx-${idx}-${g.pos}`}
                  aria-hidden="true"
                  style={{
                    transform: `translate3d(${g.pos}px, ${g.start}px, 0)`,
                    height: Math.max(1, g.end - g.start),
                  }}
                  className="pointer-events-none absolute top-0 left-0 z-20 w-[1px] bg-white/55 shadow-[0_0_6px_rgba(255,255,255,0.45)]"
                />
              ) : (
                <div
                  key={`gy-${idx}-${g.pos}`}
                  aria-hidden="true"
                  style={{
                    transform: `translate3d(${g.start}px, ${g.pos}px, 0)`,
                    width: Math.max(1, g.end - g.start),
                  }}
                  className="pointer-events-none absolute top-0 left-0 z-20 h-[1px] bg-white/55 shadow-[0_0_6px_rgba(255,255,255,0.45)]"
                />
              )
            )}
          </>
        )}

        {layoutList.map((item) => {
          const otherObstacles: LayoutObstacle[] = [
            ...layoutList
              .filter((other) => other.id !== item.id)
              .map((other) => ({
                x: other.x,
                y: other.y,
                width: other.width,
                height: other.height,
                kind: 'widget' as const,
              })),
            ...iconObstacles,
          ];

          return (
            <DraggableWidget
              key={item.id}
              id={item.id}
              width={item.width}
              height={item.height}
              x={item.x}
              y={item.y}
              boundsW={viewport.w}
              boundsH={viewport.h}
              inverted={inverted}
              otherObstacles={otherObstacles}
              locale={locale}
              onDragPreviewChange={setActiveDragPreview}
              onCommitPosition={handleCommitPosition}
            >
              {renderWidgetBody(item.id)}
            </DraggableWidget>
          );
        })}

      </aside>

      <WidgetGalleryModal
        open={galleryOpen}
        activeIds={activeWidgetIds}
        locale={locale}
        canFitWidget={canFitWidget}
        renderWidgetPreview={renderWidgetBody}
        onClose={onCloseGallery}
      />
    </>
  );
}
