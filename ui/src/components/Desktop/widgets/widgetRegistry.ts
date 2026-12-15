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

export const WIDGET_GAP = 14;
export const WIDGET_GRID_PITCH = 172; // 158 + 14
export const WIDGET_ICON_GAP = 16;
const SNAP_THRESHOLD_PX = 22;

export interface LayoutObstacle {
  x: number;
  y: number;
  width: number;
  height: number;
  kind: 'widget' | 'icon';
}

export interface SnapGuide {
  axis: 'x' | 'y';
  pos: number;
  start: number;
  end: number;
}

export interface SmartSnapResult {
  x: number;
  y: number;
  guides: SnapGuide[];
  valid: boolean;
}

export interface WidgetLayoutRect {
  id: WidgetId;
  x: number;
  y: number;
  width: number;
  height: number;
}

export const WIDGET_DOCK_ZONE_H = 64;
const WIDGET_MIN_EDGE_PAD = 16;
const WIDGET_SNAP_EDGE_PAD = 24;

export function getPresetWidgetPositions(inverted: boolean): Record<string, WidgetPosition> {
  const baseTop = (inverted ? WIDGET_DOCK_ZONE_H : 0) + WIDGET_SNAP_EDGE_PAD;
  return {
    calendar: { x: WIDGET_SNAP_EDGE_PAD, y: baseTop },
    weather: { x: 196, y: baseTop },
    'flip-clock': { x: 368, y: baseTop },
    'system-graphs': { x: WIDGET_SNAP_EDGE_PAD, y: baseTop + 172 },
    'sticky-note': { x: 368, y: baseTop + 172 },
  };
}

function getWidgetSafeBounds(boundsW: number, boundsH: number, width: number, height: number, inverted: boolean) {
  const usableTop = inverted ? WIDGET_DOCK_ZONE_H : 0;
  const usableBottom = boundsH - (inverted ? 0 : WIDGET_DOCK_ZONE_H);
  const minX = WIDGET_MIN_EDGE_PAD;
  const maxX = Math.max(minX, boundsW - width - WIDGET_MIN_EDGE_PAD);
  const minY = usableTop + WIDGET_MIN_EDGE_PAD;
  const maxY = Math.max(minY, usableBottom - height - WIDGET_MIN_EDGE_PAD);
  return { usableTop, usableBottom, minX, maxX, minY, maxY };
}

export function clampWidgetPosition(
  pos: WidgetPosition,
  width: number,
  height: number,
  boundsW: number,
  boundsH: number,
  inverted: boolean
): WidgetPosition {
  const { minX, maxX, minY, maxY } = getWidgetSafeBounds(boundsW, boundsH, width, height, inverted);
  return {
    x: Math.round(Math.max(minX, Math.min(maxX, pos.x))),
    y: Math.round(Math.max(minY, Math.min(maxY, pos.y))),
  };
}

function overlapsObstacle(
  x: number,
  y: number,
  w: number,
  h: number,
  ob: LayoutObstacle
): boolean {
  const pad = ob.kind === 'icon' ? 12 : 10;
  return (
    x < ob.x + ob.width + pad &&
    x + w + pad > ob.x &&
    y < ob.y + ob.height + pad &&
    y + h + pad > ob.y
  );
}

function hasAnyCollision(
  x: number,
  y: number,
  w: number,
  h: number,
  obstacles: LayoutObstacle[]
): boolean {
  for (const ob of obstacles) {
    if (overlapsObstacle(x, y, w, h, ob)) return true;
  }
  return false;
}

function findClosestNonCollidingCandidate(
  anchor: WidgetPosition,
  targetX: number,
  targetY: number,
  width: number,
  height: number,
  obstacles: LayoutObstacle[],
  blockingObstacles: LayoutObstacle[],
  boundsW: number,
  boundsH: number,
  inverted: boolean
): WidgetPosition | null {
  const { usableTop, minX, maxX, minY, maxY } = getWidgetSafeBounds(boundsW, boundsH, width, height, inverted);
  const baseTop = usableTop + WIDGET_SNAP_EDGE_PAD;

  const candidates: WidgetPosition[] = [];
  for (const ob of obstacles) {
    if (!overlapsObstacle(targetX, targetY, width, height, ob)) continue;
    const gap = ob.kind === 'icon' ? WIDGET_ICON_GAP : WIDGET_GAP;
    candidates.push(
      { x: ob.x + ob.width + gap, y: targetY },
      { x: ob.x - width - gap, y: targetY },
      { x: targetX, y: ob.y + ob.height + gap },
      { x: targetX, y: ob.y - height - gap },
      { x: ob.x + ob.width + gap, y: ob.y },
      { x: ob.x - width - gap, y: ob.y },
      { x: ob.x, y: ob.y + ob.height + gap },
      { x: ob.x, y: ob.y - height - gap }
    );
  }

  for (let gx = 24; gx <= maxX; gx += WIDGET_GRID_PITCH) {
    for (let gy = baseTop; gy <= maxY; gy += WIDGET_GRID_PITCH) {
      candidates.push({ x: gx, y: gy });
    }
  }

  let bestCandidate: WidgetPosition | null = null;
  let bestDistSq = Number.POSITIVE_INFINITY;

  for (const rawCand of candidates) {
    const c = clampWidgetPosition(rawCand, width, height, boundsW, boundsH, inverted);
    if (hasAnyCollision(c.x, c.y, width, height, blockingObstacles)) continue;
    const dSq = (c.x - anchor.x) ** 2 + (c.y - anchor.y) ** 2;
    if (dSq < bestDistSq) {
      bestDistSq = dSq;
      bestCandidate = c;
    }
  }

  if (bestCandidate) return bestCandidate;

  // Fine radial search when standard grid slots are packed
  for (let radius = 24; radius <= 520; radius += 24) {
    const offsets = [
      { x: anchor.x - radius, y: anchor.y },
      { x: anchor.x + radius, y: anchor.y },
      { x: anchor.x, y: anchor.y + radius },
      { x: anchor.x, y: anchor.y - radius },
      { x: anchor.x - radius, y: anchor.y + radius },
      { x: anchor.x - radius, y: anchor.y - radius },
      { x: anchor.x + radius, y: anchor.y + radius },
      { x: anchor.x + radius, y: anchor.y - radius },
    ];
    for (const off of offsets) {
      const c = clampWidgetPosition(off, width, height, boundsW, boundsH, inverted);
      if (!hasAnyCollision(c.x, c.y, width, height, blockingObstacles)) {
        return c;
      }
    }
  }

  // Last-resort full-desktop scan so a genuinely open non-grid pocket is never missed
  for (let gx = minX; gx <= maxX; gx += 24) {
    for (let gy = minY; gy <= maxY; gy += 24) {
      const c = clampWidgetPosition({ x: gx, y: gy }, width, height, boundsW, boundsH, inverted);
      if (!hasAnyCollision(c.x, c.y, width, height, blockingObstacles)) {
        const dSq = (c.x - anchor.x) ** 2 + (c.y - anchor.y) ** 2;
        if (dSq < bestDistSq) {
          bestDistSq = dSq;
          bestCandidate = c;
        }
      }
    }
  }

  return bestCandidate;
}

export function resolveSmartWidgetSnap(
  rawPos: WidgetPosition,
  width: number,
  height: number,
  obstacles: LayoutObstacle[],
  boundsW: number,
  boundsH: number,
  inverted: boolean
): SmartSnapResult {
  const clamped = clampWidgetPosition(rawPos, width, height, boundsW, boundsH, inverted);
  const widgetObstacles = obstacles.filter((o) => o.kind === 'widget');
  const { usableTop, usableBottom, minX, maxX, minY, maxY } = getWidgetSafeBounds(
    boundsW,
    boundsH,
    width,
    height,
    inverted
  );
  const baseTop = usableTop + WIDGET_SNAP_EDGE_PAD;

  interface AxisCand {
    val: number;
    dist: number;
    priority: number; // 1 = neighbor widget/icon, 2 = margin/grid
  }

  let bestX: AxisCand | null = null;
  let bestY: AxisCand | null = null;

  const tryAxis = (
    cur: AxisCand | null,
    target: number,
    curVal: number,
    minBound: number,
    maxBound: number,
    priority: number
  ): AxisCand | null => {
    const v = Math.round(target);
    if (v < minBound || v > maxBound) return cur;
    const dist = Math.abs(v - curVal);
    if (dist > SNAP_THRESHOLD_PX) return cur;
    if (!cur) return { val: v, dist, priority };
    if (priority < cur.priority && dist <= cur.dist + 8) return { val: v, dist, priority };
    if (priority > cur.priority && cur.dist <= dist + 8) return cur;
    return dist < cur.dist ? { val: v, dist, priority } : cur;
  };

  for (const ob of obstacles) {
    const gap = ob.kind === 'icon' ? WIDGET_ICON_GAP : WIDGET_GAP;
    const obCenterX = ob.x + ob.width / 2;
    const obCenterY = ob.y + ob.height / 2;

    const xTargets = [
      ob.x,
      ob.x + ob.width - width,
      obCenterX - width / 2,
      ob.x + ob.width + gap,
      ob.x - width - gap,
    ];
    for (const xt of xTargets) {
      bestX = tryAxis(bestX, xt, clamped.x, minX, maxX, 1);
    }

    const yTargets = [
      ob.y,
      ob.y + ob.height - height,
      obCenterY - height / 2,
      ob.y + ob.height + gap,
      ob.y - height - gap,
    ];
    for (const yt of yTargets) {
      bestY = tryAxis(bestY, yt, clamped.y, minY, maxY, 1);
    }
  }

  bestX = tryAxis(bestX, WIDGET_SNAP_EDGE_PAD, clamped.x, minX, maxX, 2);
  bestX = tryAxis(bestX, boundsW - width - WIDGET_SNAP_EDGE_PAD, clamped.x, minX, maxX, 2);
  for (let gx = WIDGET_SNAP_EDGE_PAD; gx <= maxX; gx += WIDGET_GRID_PITCH) {
    bestX = tryAxis(bestX, gx, clamped.x, minX, maxX, 2);
  }

  bestY = tryAxis(bestY, baseTop, clamped.y, minY, maxY, 2);
  bestY = tryAxis(bestY, usableBottom - height - WIDGET_SNAP_EDGE_PAD, clamped.y, minY, maxY, 2);
  for (let gy = baseTop; gy <= maxY; gy += WIDGET_GRID_PITCH) {
    bestY = tryAxis(bestY, gy, clamped.y, minY, maxY, 2);
  }

  let snapX = bestX ? bestX.val : Math.round(clamped.x / 8) * 8;
  let snapY = bestY ? bestY.val : Math.round(clamped.y / 8) * 8;
  const clampedSnap = clampWidgetPosition({ x: snapX, y: snapY }, width, height, boundsW, boundsH, inverted);
  snapX = clampedSnap.x;
  snapY = clampedSnap.y;

  // Priority 1: avoid colliding with BOTH other widgets and desktop icons
  if (hasAnyCollision(snapX, snapY, width, height, obstacles)) {
    const cleanBoth = findClosestNonCollidingCandidate(
      clamped,
      snapX,
      snapY,
      width,
      height,
      obstacles,
      obstacles,
      boundsW,
      boundsH,
      inverted
    );

    if (cleanBoth) {
      snapX = cleanBoth.x;
      snapY = cleanBoth.y;
    } else if (hasAnyCollision(snapX, snapY, width, height, widgetObstacles)) {
      // Priority 2: no icon-free pocket exists -> keep strictly free of other widgets (icons reflow around!)
      const cleanWidgets = findClosestNonCollidingCandidate(
        clamped,
        snapX,
        snapY,
        width,
        height,
        widgetObstacles,
        widgetObstacles,
        boundsW,
        boundsH,
        inverted
      );
      if (cleanWidgets) {
        snapX = cleanWidgets.x;
        snapY = cleanWidgets.y;
      } else {
        // Entire desktop is packed with widgets -> block & spring back on release
        return { x: clamped.x, y: clamped.y, guides: [], valid: false };
      }
    }
    // Else: snapped position itself overlaps only icons (and zero widgets) -> valid! Icons reflow around it.
  }

  // Emit localized alignment guides where final slot aligns cleanly with neighbors
  const guides: SnapGuide[] = [];
  const seenKeys = new Set<string>();
  const addGuide = (axis: 'x' | 'y', pos: number, aStart: number, aEnd: number) => {
    const p = Math.round(pos);
    const start = Math.round(Math.min(aStart, aEnd));
    const end = Math.round(Math.max(aStart, aEnd));
    if (end - start < 10) return;
    const key = `${axis}:${p}`;
    if (seenKeys.has(key)) return;
    seenKeys.add(key);
    guides.push({ axis, pos: p, start, end });
  };

  for (const ob of obstacles) {
    const nearX = Math.abs(ob.x - snapX) < 520;
    const nearY = Math.abs(ob.y - snapY) < 420;
    if (!nearX || !nearY) continue;

    if (Math.abs(snapX - ob.x) <= 1) {
      addGuide('x', ob.x, Math.min(snapY, ob.y), Math.max(snapY + height, ob.y + ob.height));
    } else if (Math.abs(snapX + width - (ob.x + ob.width)) <= 1) {
      addGuide('x', ob.x + ob.width, Math.min(snapY, ob.y), Math.max(snapY + height, ob.y + ob.height));
    } else if (Math.abs(snapX + width / 2 - (ob.x + ob.width / 2)) <= 1) {
      addGuide('x', ob.x + ob.width / 2, Math.min(snapY, ob.y), Math.max(snapY + height, ob.y + ob.height));
    }

    if (Math.abs(snapY - ob.y) <= 1) {
      addGuide('y', ob.y, Math.min(snapX, ob.x), Math.max(snapX + width, ob.x + ob.width));
    } else if (Math.abs(snapY + height - (ob.y + ob.height)) <= 1) {
      addGuide('y', ob.y + ob.height, Math.min(snapX, ob.x), Math.max(snapX + width, ob.x + ob.width));
    } else if (Math.abs(snapY + height / 2 - (ob.y + ob.height / 2)) <= 1) {
      addGuide('y', ob.y + ob.height / 2, Math.min(snapX, ob.x), Math.max(snapX + width, ob.x + ob.width));
    }
  }

  return { x: snapX, y: snapY, guides, valid: true };
}

export function findOpenWidgetPosition(
  id: WidgetId,
  occupied: Array<{ x: number; y: number; width: number; height: number }>,
  boundsW: number,
  boundsH: number,
  inverted: boolean,
  extraObstacles: LayoutObstacle[] = []
): WidgetPosition | null {
  const meta = WIDGET_MAP[id];
  const { usableTop, usableBottom, minX, maxX, minY: scanMinY, maxY: scanMaxY } = getWidgetSafeBounds(
    boundsW,
    boundsH,
    meta.width,
    meta.height,
    inverted
  );
  const gridMinY = usableTop + WIDGET_SNAP_EDGE_PAD;
  const gridMaxY = Math.max(gridMinY, usableBottom - meta.height - WIDGET_SNAP_EDGE_PAD);
  const gridMaxX = Math.max(WIDGET_SNAP_EDGE_PAD, boundsW - meta.width - WIDGET_SNAP_EDGE_PAD);
  const widgetObstacles: LayoutObstacle[] = occupied.map((o) => ({
    ...o,
    kind: 'widget' as const,
  }));
  const allObstacles: LayoutObstacle[] = [...widgetObstacles, ...extraObstacles];

  // Pass 1: 172px grid avoiding both widgets & icons
  for (let x = WIDGET_SNAP_EDGE_PAD; x <= gridMaxX; x += WIDGET_GRID_PITCH) {
    for (let y = gridMinY; y <= gridMaxY; y += WIDGET_GRID_PITCH) {
      if (!hasAnyCollision(x, y, meta.width, meta.height, allObstacles)) {
        return { x, y };
      }
    }
  }

  // Pass 2: 172px grid avoiding only other widgets (icons will reflow around widget)
  for (let x = WIDGET_SNAP_EDGE_PAD; x <= gridMaxX; x += WIDGET_GRID_PITCH) {
    for (let y = gridMinY; y <= gridMaxY; y += WIDGET_GRID_PITCH) {
      if (!hasAnyCollision(x, y, meta.width, meta.height, widgetObstacles)) {
        return { x, y };
      }
    }
  }

  // Pass 3: fine 24px pocket scan avoiding other widgets
  for (let x = minX; x <= maxX; x += 24) {
    for (let y = scanMinY; y <= scanMaxY; y += 24) {
      if (!hasAnyCollision(x, y, meta.width, meta.height, widgetObstacles)) {
        return { x, y };
      }
    }
  }

  return null;
}

export function computeWidgetLayout(
  activeIds: WidgetId[],
  savedPositions: Record<string, WidgetPosition>,
  boundsW: number,
  boundsH: number,
  inverted: boolean,
  iconObstacles: LayoutObstacle[] = []
): WidgetLayoutRect[] {
  const presets = getPresetWidgetPositions(inverted);
  const occupied: Array<{ x: number; y: number; width: number; height: number }> = [];
  const occupiedObstacles: LayoutObstacle[] = [];
  const list: WidgetLayoutRect[] = [];

  for (const id of activeIds) {
    const meta = WIDGET_MAP[id];
    const rawPos = savedPositions[id] ?? presets[id];
    let pos: WidgetPosition | null = null;

    if (rawPos) {
      const clamped = clampWidgetPosition(rawPos, meta.width, meta.height, boundsW, boundsH, inverted);
      if (!hasAnyCollision(clamped.x, clamped.y, meta.width, meta.height, occupiedObstacles)) {
        pos = clamped;
      } else {
        // Safety net: if clamping after layout flip/screen resize causes an overlap, resolve cleanly without overlapping!
        pos =
          findClosestNonCollidingCandidate(
            clamped,
            clamped.x,
            clamped.y,
            meta.width,
            meta.height,
            occupiedObstacles,
            occupiedObstacles,
            boundsW,
            boundsH,
            inverted
          ) ?? findOpenWidgetPosition(id, occupied, boundsW, boundsH, inverted, iconObstacles);
      }
    } else {
      pos = findOpenWidgetPosition(id, occupied, boundsW, boundsH, inverted, iconObstacles);
    }

    if (!pos) {
      pos = clampWidgetPosition(
        {
          x: WIDGET_SNAP_EDGE_PAD + (occupied.length % 4) * 32,
          y: (inverted ? WIDGET_DOCK_ZONE_H : 0) + WIDGET_SNAP_EDGE_PAD + (occupied.length % 3) * 32,
        },
        meta.width,
        meta.height,
        boundsW,
        boundsH,
        inverted
      );
    }

    occupied.push({ x: pos.x, y: pos.y, width: meta.width, height: meta.height });
    occupiedObstacles.push({ x: pos.x, y: pos.y, width: meta.width, height: meta.height, kind: 'widget' });
    list.push({ id, x: pos.x, y: pos.y, width: meta.width, height: meta.height });
  }

  return list;
}
