import { useEffect, useMemo, useRef, useState } from 'react';
import { LayoutGrid, X } from 'lucide-react';
import { harmonyBridge } from '../../bridge/harmonyBridge';
import type {
  MediaSessionInfo,
  ShellSettings,
  SystemStatus,
  TimerState,
  UiLocaleBundle,
  WidgetPosition,
} from '../../bridge/types';
import { tr } from '../../i18n/i18n';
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
  DEFAULT_ACTIVE_WIDGETS,
  findOpenWidgetPosition,
  getPresetWidgetPositions,
  WIDGET_MAP,
  type WidgetId,
} from './widgets/widgetRegistry';
import { WidgetGalleryModal } from './widgets/WidgetGalleryModal';

function DraggableWidget({
  id,
  width,
  height,
  x,
  y,
  boundsW,
  boundsH,
  inverted,
  locale,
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
  locale?: UiLocaleBundle;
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

    const clamped = clampWidgetPosition(
      { x: st.originX + dx, y: st.originY + dy },
      width,
      height,
      boundsW,
      boundsH,
      inverted
    );
    setDragOffset(clamped);
  };

  const finishDrag = (e: React.PointerEvent<HTMLDivElement>, cancelled: boolean) => {
    const st = dragRef.current;
    if (!st || st.pointerId !== e.pointerId) return;
    dragRef.current = null;

    if (st.active && !cancelled) {
      const dx = e.clientX - st.startClientX;
      const dy = e.clientY - st.startClientY;
      const snapped = clampWidgetPosition(
        {
          x: Math.round((st.originX + dx) / 8) * 8,
          y: Math.round((st.originY + dy) / 8) * 8,
        },
        width,
        height,
        boundsW,
        boundsH,
        inverted
      );
      setDragOffset(null);
      harmonyBridge.widgetMove(id, snapped.x, snapped.y);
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
        onClick={() => harmonyBridge.widgetHide(id)}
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
  inverted = false,
  locale,
  galleryOpen,
  onOpenGallery,
  onCloseGallery,
}: {
  system: SystemStatus;
  settings: ShellSettings;
  timer?: TimerState;
  media?: MediaSessionInfo;
  photoDataUrls?: string[];
  inverted?: boolean;
  locale?: UiLocaleBundle;
  galleryOpen: boolean;
  onOpenGallery: () => void;
  onCloseGallery: () => void;
}) {
  const [viewport, setViewport] = useState(() => ({
    w: typeof window !== 'undefined' ? window.innerWidth : 1920,
    h: typeof window !== 'undefined' ? window.innerHeight : 1080,
  }));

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

  // Compute collision-free coordinates for every active widget
  const layoutList = useMemo(() => {
    const saved = settings.widgetPositions ?? {};
    const presets = getPresetWidgetPositions(inverted);
    const occupied: Array<{ x: number; y: number; width: number; height: number }> = [];
    const list: Array<{ id: WidgetId; x: number; y: number; width: number; height: number }> = [];

    for (const id of activeWidgetIds) {
      const meta = WIDGET_MAP[id];
      const rawPos = saved[id] ?? presets[id];
      const pos = rawPos
        ? clampWidgetPosition(rawPos, meta.width, meta.height, viewport.w, viewport.h, inverted)
        : findOpenWidgetPosition(id, occupied, viewport.w, viewport.h, inverted);
      occupied.push({ x: pos.x, y: pos.y, width: meta.width, height: meta.height });
      list.push({ id, x: pos.x, y: pos.y, width: meta.width, height: meta.height });
    }
    return list;
  }, [activeWidgetIds, settings.widgetPositions, inverted, viewport.w, viewport.h]);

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
        {layoutList.map((item) => (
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
            locale={locale}
          >
            {renderWidgetBody(item.id)}
          </DraggableWidget>
        ))}

        {/* Discreet 1-click "+ Widget" gallery trigger tucked in bottom-left */}
        <button
          type="button"
          onClick={onOpenGallery}
          onPointerDown={(e) => e.stopPropagation()}
          onContextMenu={(e) => e.stopPropagation()}
          className={`pointer-events-auto absolute left-5 z-20 flex items-center gap-1.5 rounded-full border border-white/12 bg-[#16171C]/90 px-3 py-1.5 text-[11.5px] font-semibold text-white/85 opacity-50 shadow-lg transition-all hover:opacity-100 hover:bg-[#1E2028] ${
            inverted ? 'bottom-5' : 'bottom-[74px]'
          }`}
        >
          <LayoutGrid className="h-3.5 w-3.5 text-[#FF9F0A]" />
          <span>{tr(locale, 'widgetLib.openPill')}</span>
        </button>
      </aside>

      <WidgetGalleryModal
        open={galleryOpen}
        activeIds={activeWidgetIds}
        locale={locale}
        renderWidgetPreview={renderWidgetBody}
        onClose={onCloseGallery}
      />
    </>
  );
}
