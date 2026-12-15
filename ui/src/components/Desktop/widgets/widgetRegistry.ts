import type { CSSProperties } from 'react';
import type { WidgetPosition } from '../../../bridge/types';

export type WidgetId =
  | 'calendar'
  | 'today-date'
  | 'weather'
  | 'weather-forecast'
  | 'sun-moon'
  | 'flip-clock'
  | 'analog-clock'
  | 'word-clock'
  | 'world-clock'
  | 'year-progress'
  | 'countdown'
  | 'system-graphs'
  | 'battery-power'
  | 'network-speed'
  | 'storage'
  | 'quick-controls'
  | 'tasks-notes'
  | 'sticky-note'
  | 'timer'
  | 'habit-tracker'
  | 'calculator'
  | 'currency'
  | 'now-playing'
  | 'photo-frame';

export type WidgetCategory =
  | 'all'
  | 'time'
  | 'calendar'
  | 'system'
  | 'productivity'
  | 'media';

export interface WidgetMeta {
  id: WidgetId;
  category: Exclude<WidgetCategory, 'all'>;
  width: number;
  height: number;
  sizeTag: '1×1' | '2×1';
  titleKey: string;
  descKey: string;
  accentGradient: string;
  badgeText: string;
}

export const MATTE_OBSIDIAN_STYLE: CSSProperties = {
  backgroundColor: '#141519',
  boxShadow:
    'inset 0 1px 0 rgba(255,255,255,0.075), inset 0 0 0 1px rgba(255,255,255,0.065), 0 16px 34px rgba(0,0,0,0.44)',
};

export const MATTE_PAPER_STYLE: CSSProperties = {
  backgroundColor: '#FBFBFC',
  boxShadow: 'inset 0 0 0 1px rgba(15,23,42,0.08), 0 16px 32px rgba(0,0,0,0.28)',
};

export const DEFAULT_ACTIVE_WIDGETS: WidgetId[] = [
  'calendar',
  'weather',
  'flip-clock',
  'system-graphs',
  'sticky-note',
];

export const WIDGET_CATALOG: WidgetMeta[] = [
  // Calendar & Weather (5)
  {
    id: 'calendar',
    category: 'calendar',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.calendar.title',
    descKey: 'widgetLib.calendar.desc',
    accentGradient: 'linear-gradient(145deg, #FF3B30 0%, #FB7185 100%)',
    badgeText: '15',
  },
  {
    id: 'today-date',
    category: 'calendar',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.todayDate.title',
    descKey: 'widgetLib.todayDate.desc',
    accentGradient: 'linear-gradient(145deg, #E11D48 0%, #FB7185 100%)',
    badgeText: '31',
  },
  {
    id: 'weather',
    category: 'calendar',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.weather.title',
    descKey: 'widgetLib.weather.desc',
    accentGradient: 'linear-gradient(145deg, #1761B8 0%, #4A9DE5 100%)',
    badgeText: '☀',
  },
  {
    id: 'weather-forecast',
    category: 'calendar',
    width: 330,
    height: 158,
    sizeTag: '2×1',
    titleKey: 'widgetLib.weatherForecast.title',
    descKey: 'widgetLib.weatherForecast.desc',
    accentGradient: 'linear-gradient(145deg, #0369A1 0%, #38BDF8 100%)',
    badgeText: '5D',
  },
  {
    id: 'sun-moon',
    category: 'calendar',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.sunMoon.title',
    descKey: 'widgetLib.sunMoon.desc',
    accentGradient: 'linear-gradient(145deg, #EA580C 0%, #1E1B4B 100%)',
    badgeText: '◐',
  },

  // Time & Clocks (6)
  {
    id: 'flip-clock',
    category: 'time',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.flipClock.title',
    descKey: 'widgetLib.flipClock.desc',
    accentGradient: 'linear-gradient(145deg, #272932 0%, #141519 100%)',
    badgeText: '09:41',
  },
  {
    id: 'analog-clock',
    category: 'time',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.analogClock.title',
    descKey: 'widgetLib.analogClock.desc',
    accentGradient: 'linear-gradient(145deg, #F8FAFC 0%, #CBD5E1 100%)',
    badgeText: '◷',
  },
  {
    id: 'word-clock',
    category: 'time',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.wordClock.title',
    descKey: 'widgetLib.wordClock.desc',
    accentGradient: 'linear-gradient(145deg, #4338CA 0%, #1E1B4B 100%)',
    badgeText: 'TXT',
  },
  {
    id: 'world-clock',
    category: 'time',
    width: 330,
    height: 158,
    sizeTag: '2×1',
    titleKey: 'widgetLib.worldClock.title',
    descKey: 'widgetLib.worldClock.desc',
    accentGradient: 'linear-gradient(145deg, #1E293B 0%, #0F172A 100%)',
    badgeText: 'UTC',
  },
  {
    id: 'year-progress',
    category: 'time',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.yearProgress.title',
    descKey: 'widgetLib.yearProgress.desc',
    accentGradient: 'linear-gradient(145deg, #0D9488 0%, #064E3B 100%)',
    badgeText: '365',
  },
  {
    id: 'countdown',
    category: 'time',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.countdown.title',
    descKey: 'widgetLib.countdown.desc',
    accentGradient: 'linear-gradient(145deg, #EA580C 0%, #BE123C 100%)',
    badgeText: 'D-7',
  },

  // System & Hardware (5)
  {
    id: 'system-graphs',
    category: 'system',
    width: 330,
    height: 158,
    sizeTag: '2×1',
    titleKey: 'widgetLib.systemGraphs.title',
    descKey: 'widgetLib.systemGraphs.desc',
    accentGradient: 'linear-gradient(145deg, #1E293B 0%, #0F172A 100%)',
    badgeText: 'CPU',
  },
  {
    id: 'battery-power',
    category: 'system',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.batteryPower.title',
    descKey: 'widgetLib.batteryPower.desc',
    accentGradient: 'linear-gradient(145deg, #16A34A 0%, #14532D 100%)',
    badgeText: '⚡',
  },
  {
    id: 'network-speed',
    category: 'system',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.networkSpeed.title',
    descKey: 'widgetLib.networkSpeed.desc',
    accentGradient: 'linear-gradient(145deg, #047857 0%, #064E3B 100%)',
    badgeText: '↓↑',
  },
  {
    id: 'storage',
    category: 'system',
    width: 330,
    height: 158,
    sizeTag: '2×1',
    titleKey: 'widgetLib.storage.title',
    descKey: 'widgetLib.storage.desc',
    accentGradient: 'linear-gradient(145deg, #E2E8F0 0%, #94A3B8 100%)',
    badgeText: 'SSD',
  },
  {
    id: 'quick-controls',
    category: 'system',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.quickControls.title',
    descKey: 'widgetLib.quickControls.desc',
    accentGradient: 'linear-gradient(145deg, #334155 0%, #1E293B 100%)',
    badgeText: '⚙',
  },

  // Productivity & Tools (6)
  {
    id: 'tasks-notes',
    category: 'productivity',
    width: 330,
    height: 158,
    sizeTag: '2×1',
    titleKey: 'widgetLib.tasksNotes.title',
    descKey: 'widgetLib.tasksNotes.desc',
    accentGradient: 'linear-gradient(145deg, #FF9F0A 0%, #B45309 100%)',
    badgeText: '✓',
  },
  {
    id: 'sticky-note',
    category: 'productivity',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.stickyNote.title',
    descKey: 'widgetLib.stickyNote.desc',
    accentGradient: 'linear-gradient(145deg, #FEF08A 0%, #FACC15 100%)',
    badgeText: '✎',
  },
  {
    id: 'timer',
    category: 'productivity',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.timer.title',
    descKey: 'widgetLib.timer.desc',
    accentGradient: 'linear-gradient(145deg, #D97706 0%, #78350F 100%)',
    badgeText: '25m',
  },
  {
    id: 'habit-tracker',
    category: 'productivity',
    width: 330,
    height: 158,
    sizeTag: '2×1',
    titleKey: 'widgetLib.habitTracker.title',
    descKey: 'widgetLib.habitTracker.desc',
    accentGradient: 'linear-gradient(145deg, #7C3AED 0%, #4C1D95 100%)',
    badgeText: '7d',
  },
  {
    id: 'calculator',
    category: 'productivity',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.calculator.title',
    descKey: 'widgetLib.calculator.desc',
    accentGradient: 'linear-gradient(145deg, #F59E0B 0%, #1F2937 100%)',
    badgeText: '+=',
  },
  {
    id: 'currency',
    category: 'productivity',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.currency.title',
    descKey: 'widgetLib.currency.desc',
    accentGradient: 'linear-gradient(145deg, #15803D 0%, #052E16 100%)',
    badgeText: '$€',
  },

  // Media & Lifestyle (2)
  {
    id: 'now-playing',
    category: 'media',
    width: 330,
    height: 158,
    sizeTag: '2×1',
    titleKey: 'widgetLib.nowPlaying.title',
    descKey: 'widgetLib.nowPlaying.desc',
    accentGradient: 'linear-gradient(145deg, #DB2777 0%, #701A75 100%)',
    badgeText: '♪',
  },
  {
    id: 'photo-frame',
    category: 'media',
    width: 158,
    height: 158,
    sizeTag: '1×1',
    titleKey: 'widgetLib.photoFrame.title',
    descKey: 'widgetLib.photoFrame.desc',
    accentGradient: 'linear-gradient(145deg, #0284C7 0%, #1E293B 100%)',
    badgeText: '▣',
  },
];

export const WIDGET_MAP: Record<WidgetId, WidgetMeta> = Object.fromEntries(
  WIDGET_CATALOG.map((w) => [w.id, w])
) as Record<WidgetId, WidgetMeta>;

export function getPresetWidgetPositions(inverted: boolean): Record<string, WidgetPosition> {
  const baseTop = inverted ? 68 : 24;
  return {
    calendar: { x: 24, y: baseTop },
    weather: { x: 196, y: baseTop },
    'flip-clock': { x: 368, y: baseTop },
    'system-graphs': { x: 24, y: baseTop + 172 },
    'sticky-note': { x: 368, y: baseTop + 172 },
  };
}

export function clampWidgetPosition(
  pos: WidgetPosition,
  width: number,
  height: number,
  boundsW: number,
  boundsH: number,
  inverted: boolean
): WidgetPosition {
  const minX = 12;
  const maxX = Math.max(minX, boundsW - width - 12);
  const minY = inverted ? 68 : 16;
  const maxY = Math.max(minY, boundsH - height - (inverted ? 16 : 68));
  return {
    x: Math.round(Math.max(minX, Math.min(maxX, pos.x))),
    y: Math.round(Math.max(minY, Math.min(maxY, pos.y))),
  };
}

export function findOpenWidgetPosition(
  id: WidgetId,
  occupied: Array<{ x: number; y: number; width: number; height: number }>,
  boundsW: number,
  boundsH: number,
  inverted: boolean
): WidgetPosition {
  const meta = WIDGET_MAP[id];
  const minY = inverted ? 68 : 24;
  const maxY = Math.max(minY, boundsH - meta.height - (inverted ? 16 : 68));
  const maxX = Math.max(24, boundsW - meta.width - 140);

  for (let x = 24; x <= maxX; x += 172) {
    for (let y = minY; y <= maxY; y += 172) {
      const collides = occupied.some(
        (r) =>
          x < r.x + r.width + 8 &&
          x + meta.width + 8 > r.x &&
          y < r.y + r.height + 8 &&
          y + meta.height + 8 > r.y
      );
      if (!collides) {
        return { x, y };
      }
    }
  }

  return clampWidgetPosition(
    { x: 24 + (occupied.length % 4) * 32, y: minY + (occupied.length % 3) * 32 },
    meta.width,
    meta.height,
    boundsW,
    boundsH,
    inverted
  );
}
