import { memo, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ChevronUp, FileText, Layers } from 'lucide-react';
import { sertachUIBridge } from '../../bridge/sertachUIBridge';
import type { DesktopItem, UiLocaleBundle } from '../../bridge/types';
import { tr } from '../../i18n/i18n';

export const DESKTOP_CELL_W = 92;
export const DESKTOP_CELL_H = 98;
export const DESKTOP_DOCK_ZONE_H = 64;
export const DESKTOP_MARGIN_X = 18;
export const DESKTOP_MARGIN_Y = 18;
export const DESKTOP_MARGIN_TOP_STD = 18;
export const DESKTOP_MARGIN_BOTTOM_STD = 72;
export const DESKTOP_MARGIN_TOP_INV = 64;
export const DESKTOP_MARGIN_BOTTOM_INV = 18;

const DRAG_THRESHOLD_PX = 5;

export interface BlockedRect {
  x: number;
  y: number;
  width: number;
  height: number;
}

interface DesktopIconGridProps {
  items: DesktopItem[];
  inverted: boolean;
  selectedIds: string[];
  renamingId: string | null;
  marqueeRect: { left: number; top: number; right: number; bottom: number } | null;
  blockedRects?: BlockedRect[];
  refreshing?: boolean;
  locale?: UiLocaleBundle;
  onSelectionChange: (ids: string[]) => void;
  onStartRename: (id: string) => void;
  onFinishRename: () => void;
  onOpenItemMenu: (item: DesktopItem, x: number, y: number) => void;
}

export interface PlacedDesktopItem {
  item: DesktopItem;
  col: number;
  row: number;
  left: number;
  top: number;
}

export interface DesktopIconLayoutResult {
  placed: PlacedDesktopItem[];
  overflow: DesktopItem[];
  blockedCells: Set<string>;
}

export function computeDesktopGridMetrics(
  viewportW: number,
  viewportH: number,
  inverted: boolean
) {
  const usableTop = inverted ? DESKTOP_DOCK_ZONE_H : 0;
  const usableBottom = viewportH - (inverted ? 0 : DESKTOP_DOCK_ZONE_H);
  const usableH = Math.max(DESKTOP_CELL_H, usableBottom - usableTop);

  const maxCols = Math.max(
    1,
    Math.floor((viewportW - DESKTOP_MARGIN_X * 2) / DESKTOP_CELL_W)
  );
  const maxRows = Math.max(
    1,
    Math.floor((usableH - DESKTOP_MARGIN_Y * 2) / DESKTOP_CELL_H)
  );
  const edgeMarginX = Math.max(
    DESKTOP_MARGIN_X,
    Math.floor((viewportW - maxCols * DESKTOP_CELL_W) / 2)
  );
  const edgeMarginY = Math.max(
    DESKTOP_MARGIN_Y,
    Math.floor((usableH - maxRows * DESKTOP_CELL_H) / 2)
  );
  const marginTop = usableTop + edgeMarginY;
  return { maxCols, maxRows, edgeMarginX, edgeMarginY, marginTop, marginBottom: edgeMarginY };
}

export function computeDesktopIconLayout(
  items: DesktopItem[],
  viewportW: number,
  viewportH: number,
  inverted: boolean,
  blockedRects: BlockedRect[] = []
): DesktopIconLayoutResult {
  const { maxCols, maxRows, edgeMarginX, marginTop } = computeDesktopGridMetrics(
    viewportW,
    viewportH,
    inverted
  );

  // Mark every cell intersected by an active widget (with 8px padding) as blocked
  const blockedCells = new Set<string>();
  if (blockedRects.length > 0) {
    const pad = 8;
    for (let c = 0; c < maxCols; c++) {
      const cellLeft = viewportW - edgeMarginX - (c + 1) * DESKTOP_CELL_W;
      const cellRight = cellLeft + DESKTOP_CELL_W;
      for (let r = 0; r < maxRows; r++) {
        const cellTop = marginTop + r * DESKTOP_CELL_H;
        const cellBottom = cellTop + DESKTOP_CELL_H;
        for (const rect of blockedRects) {
          if (
            cellLeft < rect.x + rect.width + pad &&
            cellRight > rect.x - pad &&
            cellTop < rect.y + rect.height + pad &&
            cellBottom > rect.y - pad
          ) {
            blockedCells.add(`${c}:${r}`);
            break;
          }
        }
      }
    }
  }

  const occupied = new Set<string>();
  const map = new Map<string, { col: number; row: number }>();

  // 1. Honor persisted positions strictly when unoccupied and not covered by a widget
  for (const item of items) {
    if (item.col != null && item.row != null) {
      const c = Math.max(0, Math.min(maxCols - 1, item.col));
      const r = Math.max(0, Math.min(maxRows - 1, item.row));
      const key = `${c}:${r}`;
      if (!occupied.has(key) && !blockedCells.has(key)) {
        occupied.add(key);
        map.set(item.id, { col: c, row: r });
      }
    }
  }

  // 2. Reflow unplaced or widget-displaced items into free non-blocked cells top-right downward;
  // if the entire desktop is filled, collect overflow cleanly instead of stacking icons on top of each other.
  const placed: PlacedDesktopItem[] = [];
  const overflow: DesktopItem[] = [];

  for (const item of items) {
    let slot = map.get(item.id);
    if (!slot) {
      let found: { col: number; row: number } | undefined;
      for (let c = 0; c < maxCols && !found; c++) {
        for (let r = 0; r < maxRows; r++) {
          const key = `${c}:${r}`;
          if (!occupied.has(key) && !blockedCells.has(key)) {
            found = { col: c, row: r };
            occupied.add(key);
            break;
          }
        }
      }
      if (!found) {
        overflow.push(item);
        continue;
      }
      slot = found;
      map.set(item.id, slot);
    }

    placed.push({
      item,
      col: slot.col,
      row: slot.row,
      left: viewportW - edgeMarginX - (slot.col + 1) * DESKTOP_CELL_W,
      top: marginTop + slot.row * DESKTOP_CELL_H,
    });
  }

  return { placed, overflow, blockedCells };
}

export function computePlacedDesktopItems(
  items: DesktopItem[],
  viewportW: number,
  viewportH: number,
  inverted: boolean,
  blockedRects: BlockedRect[] = []
): PlacedDesktopItem[] {
  return computeDesktopIconLayout(items, viewportW, viewportH, inverted, blockedRects).placed;
}

interface DragGroupMember {
  item: DesktopItem;
  fromCol: number;
  fromRow: number;
  originLeft: number;
  originTop: number;
}

interface ActiveDragSession {
  pointerId: number;
  anchorId: string;
  startX: number;
  startY: number;
  pointerX: number;
  pointerY: number;
  dx: number;
  dy: number;
  moved: boolean;
  wasAlreadyMultiSelected: boolean;
  ctrlKey: boolean;
  capturedElement: HTMLDivElement | null;
  members: DragGroupMember[];
}

interface DropTargetItemInfo {
  id: string;
  path: string;
  kind: 'folder' | 'recycle-bin';
}

interface DragRenderSnapshot {
  dx: number;
  dy: number;
  memberIds: Set<string>;
  targets: Array<{
    itemId: string;
    col: number;
    row: number;
    left: number;
    top: number;
    isSwap: boolean;
  }>;
  swappedStaticIds: Set<string>;
  dropTargetItem: DropTargetItemInfo | null;
}

function MacFolderGlyph() {
  return (
    <svg
      viewBox="0 0 64 56"
      className="h-[52px] w-[58px] drop-shadow-[0_6px_12px_rgba(0,0,0,0.34)]"
      aria-hidden="true"
    >
      <defs>
        <linearGradient id="mac-folder-back" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stopColor="#65C3FA" />
          <stop offset="100%" stopColor="#3B9AEF" />
        </linearGradient>
        <linearGradient id="mac-folder-front" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stopColor="#89D6FF" />
          <stop offset="45%" stopColor="#5BBBF8" />
          <stop offset="100%" stopColor="#3294EC" />
        </linearGradient>
      </defs>
      <path
        d="M5 10C5 6.7 7.7 4 11 4H22.8C24.8 4 26.6 4.9 27.8 6.5L30.2 9.5H53C56.3 9.5 59 12.2 59 15.5V45C59 48.3 56.3 51 53 51H11C7.7 51 5 48.3 5 45V10Z"
        fill="url(#mac-folder-back)"
      />
      <rect x="4" y="14" width="56" height="38" rx="6.5" fill="url(#mac-folder-front)" />
      <rect x="4.5" y="14.5" width="55" height="1.2" rx="0.6" fill="#FFFFFF" fillOpacity="0.48" />
    </svg>
  );
}

export const DesktopIconGrid = memo(function DesktopIconGrid({
  items,
  inverted,
  selectedIds,
  renamingId,
  marqueeRect,
  blockedRects = [],
  refreshing = false,
  locale,
  onSelectionChange,
  onStartRename,
  onFinishRename,
  onOpenItemMenu,
}: DesktopIconGridProps) {
  const containerRef = useRef<HTMLDivElement>(null);
  const [viewport, setViewport] = useState(() => ({
    w: typeof window !== 'undefined' ? window.innerWidth : 1536,
    h: typeof window !== 'undefined' ? window.innerHeight : 838,
  }));
  const [renameDraft, setRenameDraft] = useState('');
  const [dragVisual, setDragVisual] = useState<DragRenderSnapshot | null>(null);
  const [outboundDragIds, setOutboundDragIds] = useState<Set<string>>(() => new Set());
  const [overflowOpen, setOverflowOpen] = useState(false);

  const dragRef = useRef<ActiveDragSession | null>(null);
  const rafRef = useRef<number | null>(null);
  const renameInputRef = useRef<HTMLInputElement>(null);
  const lastReportedGridRef = useRef<string>('');

  // Keep viewport strictly synced via ResizeObserver + window resize
  useEffect(() => {
    const syncSize = () => {
      const el = containerRef.current;
      const w = el && el.clientWidth > 0 ? el.clientWidth : window.innerWidth;
      const h = el && el.clientHeight > 0 ? el.clientHeight : window.innerHeight;
      setViewport((prev) => (prev.w === w && prev.h === h ? prev : { w, h }));
    };

    syncSize();
    const ro = typeof ResizeObserver !== 'undefined' ? new ResizeObserver(syncSize) : null;
    if (ro && containerRef.current) ro.observe(containerRef.current);
    window.addEventListener('resize', syncSize);
    return () => {
      ro?.disconnect();
      window.removeEventListener('resize', syncSize);
    };
  }, []);

  const { maxCols, maxRows, edgeMarginX, marginTop } = useMemo(
    () => computeDesktopGridMetrics(viewport.w, viewport.h, inverted),
    [viewport.w, viewport.h, inverted]
  );

  // Inform C# DesktopItemsService of live grid dimensions so sort & auto-placement match pixel-for-pixel
  useEffect(() => {
    const key = `${maxCols}x${maxRows}`;
    if (key === lastReportedGridRef.current) return;
    lastReportedGridRef.current = key;
    sertachUIBridge.desktopReportGridMetrics(maxCols, maxRows);
  }, [maxCols, maxRows]);

  const slotToPixel = useCallback(
    (col: number, row: number) => ({
      left: viewport.w - edgeMarginX - (col + 1) * DESKTOP_CELL_W,
      top: marginTop + row * DESKTOP_CELL_H,
    }),
    [viewport.w, edgeMarginX, marginTop]
  );

  // Deterministic collision-free slot map + widget avoidance + overflow stack
  const {
    placed: placedItems,
    overflow: overflowItems,
    blockedCells,
  } = useMemo(
    () => computeDesktopIconLayout(items, viewport.w, viewport.h, inverted, blockedRects),
    [items, viewport.w, viewport.h, inverted, blockedRects]
  );

  useEffect(() => {
    if (overflowItems.length === 0 && overflowOpen) setOverflowOpen(false);
  }, [overflowItems.length, overflowOpen]);

  // Live marquee rubber-band box selection sync
  useEffect(() => {
    if (!marqueeRect) return;
    const hitIds: string[] = [];
    for (const p of placedItems) {
      const itemLeft = p.left + 8;
      const itemTop = p.top + 4;
      const itemRight = p.left + DESKTOP_CELL_W - 8;
      const itemBottom = p.top + DESKTOP_CELL_H - 6;
      const intersects =
        itemLeft <= marqueeRect.right &&
        itemRight >= marqueeRect.left &&
        itemTop <= marqueeRect.bottom &&
        itemBottom >= marqueeRect.top;
      if (intersects) hitIds.push(p.item.id);
    }
    onSelectionChange(hitIds);
  }, [marqueeRect, placedItems, onSelectionChange]);

  // Focus inline rename input cleanly
  useEffect(() => {
    if (!renamingId) return;
    const item = items.find((i) => i.id === renamingId);
    if (item) {
      setRenameDraft(item.name);
      window.setTimeout(() => {
        renameInputRef.current?.focus();
        renameInputRef.current?.select();
      }, 10);
    }
  }, [renamingId, items]);

  // Keyboard navigation & actions for selected desktop icons
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (renamingId || selectedIds.length === 0) return;
      const activeTag = (document.activeElement?.tagName ?? '').toLowerCase();
      if (activeTag === 'input' || activeTag === 'textarea') return;

      if (e.key === 'Enter') {
        e.preventDefault();
        for (const id of selectedIds) {
          const found = placedItems.find((p) => p.item.id === id);
          if (found) sertachUIBridge.desktopOpen(found.item.path);
        }
        return;
      }

      if (e.key === 'F2' && selectedIds.length === 1) {
        const found = placedItems.find((p) => p.item.id === selectedIds[0]);
        if (found && found.item.kind !== 'recycle-bin') {
          e.preventDefault();
          onStartRename(found.item.id);
        }
        return;
      }

      if (e.key === 'Delete') {
        e.preventDefault();
        for (const id of selectedIds) {
          const found = placedItems.find((p) => p.item.id === id);
          if (found && found.item.kind !== 'recycle-bin') {
            sertachUIBridge.desktopRecycle(found.item.path);
          }
        }
        onSelectionChange([]);
        return;
      }

      if (
        e.key === 'ArrowUp' ||
        e.key === 'ArrowDown' ||
        e.key === 'ArrowLeft' ||
        e.key === 'ArrowRight'
      ) {
        e.preventDefault();
        const current = placedItems.find((p) => p.item.id === selectedIds[selectedIds.length - 1]);
        if (!current) return;

        let best: PlacedDesktopItem | null = null;
        let bestScore = Number.MAX_SAFE_INTEGER;
        for (const cand of placedItems) {
          if (cand.item.id === current.item.id) continue;
          const dx = cand.left - current.left;
          const dy = cand.top - current.top;
          if (e.key === 'ArrowRight' && dx <= 10) continue;
          if (e.key === 'ArrowLeft' && dx >= -10) continue;
          if (e.key === 'ArrowDown' && dy <= 10) continue;
          if (e.key === 'ArrowUp' && dy >= -10) continue;

          const primary =
            e.key === 'ArrowLeft' || e.key === 'ArrowRight' ? Math.abs(dx) : Math.abs(dy);
          const secondary =
            e.key === 'ArrowLeft' || e.key === 'ArrowRight' ? Math.abs(dy) : Math.abs(dx);
          const score = primary + secondary * 2.4;
          if (score < bestScore) {
            bestScore = score;
            best = cand;
          }
        }
        if (best) onSelectionChange([best.item.id]);
      }
    };

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [placedItems, renamingId, selectedIds, onSelectionChange, onStartRename]);

  // Compute exact clamped group target slots from the anchor icon's visual center
  const computeDragTargets = useCallback(
    (session: ActiveDragSession, dx: number, dy: number) => {
      const anchor =
        session.members.find((m) => m.item.id === session.anchorId) ?? session.members[0];

      // Visual center of the dragged anchor icon -> exact cell regardless of where user clicked on the icon!
      const anchorCenterX = anchor.originLeft + dx + DESKTOP_CELL_W / 2;
      const anchorCenterY = anchor.originTop + dy + DESKTOP_CELL_H / 2;

      const rawTargetCol = Math.floor(
        (viewport.w - edgeMarginX - anchorCenterX) / DESKTOP_CELL_W
      );
      const rawTargetRow = Math.floor((anchorCenterY - marginTop) / DESKTOP_CELL_H);

      let dCol = rawTargetCol - anchor.fromCol;
      let dRow = rawTargetRow - anchor.fromRow;

      // Clamp group delta so EVERY icon in a multi-select formation stays strictly inside desktop bounds
      let minAllowedDCol = -Infinity;
      let maxAllowedDCol = Infinity;
      let minAllowedDRow = -Infinity;
      let maxAllowedDRow = Infinity;
      for (const m of session.members) {
        minAllowedDCol = Math.max(minAllowedDCol, -m.fromCol);
        maxAllowedDCol = Math.min(maxAllowedDCol, maxCols - 1 - m.fromCol);
        minAllowedDRow = Math.max(minAllowedDRow, -m.fromRow);
        maxAllowedDRow = Math.min(maxAllowedDRow, maxRows - 1 - m.fromRow);
      }

      dCol = Math.max(minAllowedDCol, Math.min(maxAllowedDCol, dCol));
      dRow = Math.max(minAllowedDRow, Math.min(maxAllowedDRow, dRow));

      const memberIds = new Set(session.members.map((m) => m.item.id));
      const staticSlotMap = new Map<string, PlacedDesktopItem>();
      for (const p of placedItems) {
        if (!memberIds.has(p.item.id)) {
          staticSlotMap.set(`${p.col}:${p.row}`, p);
        }
      }

      // Check if cursor is directly over a Desktop Folder or Recycle Bin -> drop INTO it instead of swapping cells!
      const hasDroppableFile = session.members.some((m) => m.item.kind !== 'recycle-bin');
      if (hasDroppableFile) {
        const ptrCol = Math.floor(
          (viewport.w - edgeMarginX - session.pointerX) / DESKTOP_CELL_W
        );
        const ptrRow = Math.floor((session.pointerY - marginTop) / DESKTOP_CELL_H);
        if (ptrCol >= 0 && ptrCol < maxCols && ptrRow >= 0 && ptrRow < maxRows) {
          const hit = staticSlotMap.get(`${ptrCol}:${ptrRow}`);
          if (hit && (hit.item.kind === 'folder' || hit.item.kind === 'recycle-bin')) {
            return {
              dCol,
              dRow,
              memberIds,
              targets: [],
              swappedStaticIds: new Set<string>(),
              dropTargetItem: {
                id: hit.item.id,
                path: hit.item.path,
                kind: hit.item.kind,
              },
            };
          }
        }
      }

      const swappedStaticIds = new Set<string>();
      const targets = session.members.map((m) => {
        let col = Math.max(0, Math.min(maxCols - 1, m.fromCol + dCol));
        let row = Math.max(0, Math.min(maxRows - 1, m.fromRow + dRow));

        // Never drop an icon underneath an active widget: redirect to nearest unblocked cell
        if (blockedCells.has(`${col}:${row}`)) {
          let bestCol = col;
          let bestRow = row;
          let bestScore = Number.POSITIVE_INFINITY;
          for (let c = 0; c < maxCols; c++) {
            for (let r = 0; r < maxRows; r++) {
              const key = `${c}:${r}`;
              if (blockedCells.has(key)) continue;
              const occupiedPenalty = staticSlotMap.has(key) ? 0.5 : 0;
              const score = Math.hypot(c - col, r - row) + occupiedPenalty;
              if (score < bestScore) {
                bestScore = score;
                bestCol = c;
                bestRow = r;
              }
            }
          }
          col = bestCol;
          row = bestRow;
        }

        const occupant = staticSlotMap.get(`${col}:${row}`);
        if (occupant) swappedStaticIds.add(occupant.item.id);
        const { left, top } = slotToPixel(col, row);
        return {
          itemId: m.item.id,
          path: m.item.path,
          col,
          row,
          left,
          top,
          isSwap: Boolean(occupant),
        };
      });

      return { dCol, dRow, memberIds, targets, swappedStaticIds, dropTargetItem: null };
    },
    [viewport.w, edgeMarginX, marginTop, maxCols, maxRows, placedItems, blockedCells, slotToPixel]
  );

  // Cancel active drag cleanly on blur OR hand off seamlessly to native Windows OLE DoDragDrop
  useEffect(() => {
    const cancelDrag = () => {
      if (rafRef.current != null) {
        window.cancelAnimationFrame(rafRef.current);
        rafRef.current = null;
      }
      const cur = dragRef.current;
      if (cur) {
        if (cur.capturedElement?.hasPointerCapture(cur.pointerId)) {
          try {
            cur.capturedElement.releasePointerCapture(cur.pointerId);
          } catch {
            // Ignore already released capture
          }
        }
        dragRef.current = null;
        setDragVisual(null);
        sertachUIBridge.desktopDragEnd();
      }
    };

    const unsubscribeHandoff = sertachUIBridge.onNativeDragHandoff(() => {
      if (rafRef.current != null) {
        window.cancelAnimationFrame(rafRef.current);
        rafRef.current = null;
      }
      const cur = dragRef.current;
      if (!cur || !cur.moved) return;

      const droppableMembers = cur.members.filter((m) => m.item.kind !== 'recycle-bin');
      const paths = droppableMembers.map((m) => m.item.path);

      if (cur.capturedElement?.hasPointerCapture(cur.pointerId)) {
        try {
          cur.capturedElement.releasePointerCapture(cur.pointerId);
        } catch {
          // Ignore already released capture
        }
      }

      dragRef.current = null;
      setDragVisual(null);

      if (paths.length > 0) {
        // Keep original desktop icon dimmed while the native Windows Shell drag ghost follows the cursor
        setOutboundDragIds(new Set(droppableMembers.map((m) => m.item.id)));
        sertachUIBridge.desktopBeginNativeDrag(paths);
      }
    });

    const unsubscribeNativeEnd = sertachUIBridge.onNativeDragEnded(() => {
      setOutboundDragIds((prev) => (prev.size === 0 ? prev : new Set()));
    });

    window.addEventListener('blur', cancelDrag);
    return () => {
      window.removeEventListener('blur', cancelDrag);
      unsubscribeHandoff();
      unsubscribeNativeEnd();
      if (rafRef.current != null) window.cancelAnimationFrame(rafRef.current);
    };
  }, []);

  const handleIconPointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    const session = dragRef.current;
    if (!session || session.pointerId !== e.pointerId) return;

    session.pointerX = e.clientX;
    session.pointerY = e.clientY;

    const rawDx = e.clientX - session.startX;
    const rawDy = e.clientY - session.startY;
    if (!session.moved && Math.hypot(rawDx, rawDy) < DRAG_THRESHOLD_PX) return;

    if (!session.moved) {
      session.moved = true;
      const realPaths = session.members
        .filter((m) => m.item.kind !== 'recycle-bin')
        .map((m) => m.item.path);
      if (realPaths.length > 0) {
        sertachUIBridge.desktopDragStart(realPaths);
      }
    }

    // Softly clamp visual travel so dragged icon stays cleanly visible on the desktop
    const anchor =
      session.members.find((m) => m.item.id === session.anchorId) ?? session.members[0];
    const minDx = -anchor.originLeft + 4;
    const maxDx = viewport.w - DESKTOP_CELL_W - anchor.originLeft - 4;
    const minDy = -anchor.originTop + 4;
    const maxDy = viewport.h - DESKTOP_CELL_H - anchor.originTop - 4;
    session.dx = Math.max(minDx, Math.min(maxDx, rawDx));
    session.dy = Math.max(minDy, Math.min(maxDy, rawDy));

    if (rafRef.current == null) {
      rafRef.current = window.requestAnimationFrame(() => {
        rafRef.current = null;
        const cur = dragRef.current;
        if (!cur || !cur.moved) return;
        const computed = computeDragTargets(cur, cur.dx, cur.dy);
        setDragVisual({
          dx: cur.dx,
          dy: cur.dy,
          memberIds: computed.memberIds,
          targets: computed.targets,
          swappedStaticIds: computed.swappedStaticIds,
          dropTargetItem: computed.dropTargetItem,
        });
      });
    }
  };

  const finishDrag = (e: React.PointerEvent<HTMLDivElement>, cancelled: boolean) => {
    const session = dragRef.current;
    if (!session || session.pointerId !== e.pointerId) return;

    session.pointerX = e.clientX;
    session.pointerY = e.clientY;

    if (e.currentTarget.hasPointerCapture(e.pointerId)) {
      e.currentTarget.releasePointerCapture(e.pointerId);
    }

    if (rafRef.current != null) {
      window.cancelAnimationFrame(rafRef.current);
      rafRef.current = null;
    }

    dragRef.current = null;
    setDragVisual(null);
    if (session.moved) {
      sertachUIBridge.desktopDragEnd();
    }

    if (cancelled) return;

    if (session.moved) {
      const computed = computeDragTargets(session, session.dx, session.dy);
      if (computed.dropTargetItem) {
        const droppablePaths = session.members
          .filter((m) => m.item.kind !== 'recycle-bin')
          .map((m) => m.item.path);
        if (droppablePaths.length > 0) {
          sertachUIBridge.desktopDropIntoTarget(droppablePaths, computed.dropTargetItem.path, {
            ctrlKey: e.ctrlKey,
            shiftKey: e.shiftKey,
            altKey: e.altKey,
          });
          if (!e.ctrlKey && !e.altKey) {
            onSelectionChange([]);
          }
        }
        return;
      }

      if (computed.dCol !== 0 || computed.dRow !== 0) {
        sertachUIBridge.desktopMoveBatch(
          computed.targets.map((t) => ({ path: t.path, col: t.col, row: t.row })),
          maxCols,
          maxRows
        );
      }
      return;
    }

    // Clicked without dragging an icon that was already part of a multi-selection -> narrow selection to it
    if (session.wasAlreadyMultiSelected && !session.ctrlKey) {
      onSelectionChange([session.anchorId]);
    }
  };

  const commitRename = (item: DesktopItem) => {
    const trimmed = renameDraft.trim();
    if (trimmed && trimmed !== item.name) {
      sertachUIBridge.desktopRename(item.path, trimmed);
    }
    onFinishRename();
  };

  const selectedSet = useMemo(() => new Set(selectedIds), [selectedIds]);

  return (
    <div
      ref={containerRef}
      className={`pointer-events-none absolute inset-0 z-10 ${
        refreshing ? 'desktop-refresh-blink' : ''
      }`}
    >
      {/* Live Frosted Drop-Slot Ghosts (shows exact landing cell & swap feedback before release) */}
      {dragVisual?.targets.map((target) => (
        <div
          key={`ghost-${target.itemId}`}
          aria-hidden="true"
          style={{
            transform: `translate3d(${target.left + 8}px, ${target.top + 4}px, 0)`,
            width: DESKTOP_CELL_W - 16,
            height: DESKTOP_CELL_H - 12,
          }}
          className={`pointer-events-none absolute top-0 left-0 z-20 rounded-[14px] border transition-transform duration-100 ease-out ${
            target.isSwap
              ? 'border-sky-400/75 bg-sky-400/18 shadow-[0_0_16px_rgba(56,189,248,0.22)]'
              : 'border-white/38 bg-white/12 shadow-[inset_0_1px_0_rgba(255,255,255,0.22)]'
          }`}
        />
      ))}

      {placedItems.map(({ item, left, top }) => {
        const isSelected = selectedSet.has(item.id);
        const isRenaming = renamingId === item.id;
        const isDragging = Boolean(dragVisual?.memberIds.has(item.id));
        const isOutboundDragging = outboundDragIds.has(item.id);
        const isSwapTarget = Boolean(dragVisual?.swappedStaticIds.has(item.id));
        const dropTargetKind =
          dragVisual?.dropTargetItem?.id === item.id ? dragVisual.dropTargetItem.kind : null;
        const isOverFolderTarget = Boolean(dragVisual?.dropTargetItem);

        const posX = isDragging && dragVisual ? left + dragVisual.dx : left;
        const posY = isDragging && dragVisual ? top + dragVisual.dy : top;

        return (
          <div
            key={item.id}
            role="button"
            tabIndex={0}
            aria-label={item.name}
            style={{
              transform: `translate3d(${posX}px, ${posY}px, 0)`,
              width: DESKTOP_CELL_W,
            }}
            onPointerDown={(e) => {
              if (e.button === 2) {
                e.stopPropagation();
                if (!selectedSet.has(item.id)) onSelectionChange([item.id]);
                return;
              }
              if (e.button !== 0 || isRenaming) return;
              e.stopPropagation();

              const ctrlKey = e.ctrlKey || e.metaKey;
              const wasMulti = selectedSet.has(item.id) && selectedIds.length > 1;
              let nextSelection: string[];

              if (ctrlKey) {
                nextSelection = selectedSet.has(item.id)
                  ? selectedIds.filter((id) => id !== item.id)
                  : [...selectedIds, item.id];
                onSelectionChange(nextSelection);
                if (!nextSelection.includes(item.id)) return;
              } else if (wasMulti) {
                nextSelection = selectedIds;
              } else {
                nextSelection = [item.id];
                onSelectionChange(nextSelection);
              }

              const nextSet = new Set(nextSelection);
              const members: DragGroupMember[] = placedItems
                .filter((p) => nextSet.has(p.item.id))
                .map((p) => ({
                  item: p.item,
                  fromCol: p.col,
                  fromRow: p.row,
                  originLeft: p.left,
                  originTop: p.top,
                }));

              if (members.length === 0) return;

              e.currentTarget.setPointerCapture(e.pointerId);
              dragRef.current = {
                pointerId: e.pointerId,
                anchorId: item.id,
                startX: e.clientX,
                startY: e.clientY,
                pointerX: e.clientX,
                pointerY: e.clientY,
                dx: 0,
                dy: 0,
                moved: false,
                wasAlreadyMultiSelected: wasMulti,
                ctrlKey,
                capturedElement: e.currentTarget,
                members,
              };
            }}
            onPointerMove={handleIconPointerMove}
            onPointerUp={(e) => finishDrag(e, false)}
            onPointerCancel={(e) => finishDrag(e, true)}
            onDoubleClick={(e) => {
              e.stopPropagation();
              if (!isRenaming) sertachUIBridge.desktopOpen(item.path);
            }}
            onContextMenu={(e) => {
              e.preventDefault();
              e.stopPropagation();
              if (!selectedSet.has(item.id)) onSelectionChange([item.id]);
              onOpenItemMenu(item, e.clientX, e.clientY);
            }}
            className={`pointer-events-auto absolute top-0 left-0 flex flex-col items-center rounded-xl px-1 py-1.5 outline-none select-none ${
              isDragging
                ? isOverFolderTarget
                  ? 'z-40 opacity-78'
                  : 'z-40 opacity-92'
                : isOutboundDragging
                  ? 'z-10 opacity-28 transition-opacity duration-150'
                  : dropTargetKind
                    ? 'z-30 transition-all duration-150 ease-out'
                    : isSwapTarget
                      ? 'z-20 opacity-72 transition-all duration-150 ease-out'
                      : 'z-10 transition-transform duration-150 ease-out'
            }`}
          >
            {/* Icon Plate — crisp native Windows Shell icons (folders, files, .lnk, .url, Recycle Bin) */}
            <div
              className={`flex h-[60px] w-[62px] items-center justify-center rounded-[12px] transition-[background-color,transform,box-shadow] duration-150 ${
                isDragging
                  ? isOverFolderTarget
                    ? 'scale-[0.86] bg-white/14 ring-1 ring-white/30'
                    : 'scale-[1.05] bg-white/16 ring-1 ring-white/35'
                  : isOutboundDragging
                    ? 'scale-[0.94] bg-white/8'
                    : dropTargetKind === 'recycle-bin'
                    ? 'scale-[1.07] bg-rose-500/24 ring-2 ring-rose-400/90 shadow-[0_0_20px_rgba(244,63,94,0.34)]'
                    : dropTargetKind === 'folder'
                      ? 'scale-[1.07] bg-sky-400/26 ring-2 ring-sky-300/95 shadow-[0_0_20px_rgba(56,189,248,0.36)]'
                      : isSwapTarget
                        ? 'scale-[0.93] bg-sky-400/14 ring-1 ring-sky-400/45'
                        : isSelected
                          ? 'bg-white/18 ring-1 ring-white/32 backdrop-blur-md'
                          : 'hover:bg-white/8'
              }`}
            >
              {item.kind === 'image' && item.iconDataUrl ? (
                <img
                  src={item.iconDataUrl}
                  alt=""
                  draggable={false}
                  className="h-[50px] w-[54px] rounded-[7px] object-cover shadow-[0_6px_14px_rgba(0,0,0,0.38)] ring-2 ring-white/85"
                />
              ) : item.iconDataUrl ? (
                <img
                  src={item.iconDataUrl}
                  alt=""
                  draggable={false}
                  className="h-[50px] w-[50px] object-contain drop-shadow-[0_6px_12px_rgba(0,0,0,0.38)]"
                />
              ) : item.kind === 'folder' ? (
                <MacFolderGlyph />
              ) : (
                <span className="flex h-[48px] w-[44px] items-center justify-center rounded-[9px] bg-white/92 text-slate-700 shadow-[0_6px_12px_rgba(0,0,0,0.32)]">
                  <FileText className="h-6 w-6" aria-hidden="true" />
                </span>
              )}
            </div>

            {/* Label or Inline Rename Input */}
            {isRenaming ? (
              <input
                ref={renameInputRef}
                value={renameDraft}
                onChange={(e) => setRenameDraft(e.target.value)}
                onBlur={() => commitRename(item)}
                onKeyDown={(e) => {
                  e.stopPropagation();
                  if (e.key === 'Enter') commitRename(item);
                  if (e.key === 'Escape') onFinishRename();
                }}
                onPointerDown={(e) => e.stopPropagation()}
                onClick={(e) => e.stopPropagation()}
                className="mt-1 w-[86px] rounded-[5px] bg-[#0A84FF] px-1.5 py-0.5 text-center text-[11.5px] font-medium text-white outline-none ring-2 ring-sky-300"
              />
            ) : (
              <span
                className={`mt-1 line-clamp-2 max-w-[86px] rounded-[5px] px-1.5 py-[1px] text-center text-[11.5px] leading-[1.28] font-medium break-words ${
                  isSelected
                    ? 'bg-[#0A84FF] text-white shadow-xs'
                    : 'text-white [text-shadow:0_1px_3px_rgba(0,0,0,0.92),0_0_8px_rgba(0,0,0,0.55)]'
                }`}
              >
                {item.name}
              </span>
            )}
          </div>
        );
      })}

      {/* Bottom-Right Overflow Stack Pill (+N) shown only when every free desktop cell is filled */}
      {overflowItems.length > 0 && (
        <div
          onPointerDown={(e) => e.stopPropagation()}
          onContextMenu={(e) => e.stopPropagation()}
          className={`pointer-events-auto absolute right-5 z-30 flex flex-col items-end gap-2 ${
            inverted ? 'bottom-5' : 'bottom-[74px]'
          }`}
        >
          {overflowOpen && (
            <div className="max-h-[260px] w-[228px] overflow-y-auto rounded-[16px] border border-white/14 bg-[#16171C]/94 p-1.5 text-white shadow-[0_20px_50px_rgba(0,0,0,0.58)] backdrop-blur-2xl [&::-webkit-scrollbar]:w-1.5 [&::-webkit-scrollbar-thumb]:rounded-full [&::-webkit-scrollbar-thumb]:bg-white/16">
              {overflowItems.map((item) => (
                <button
                  key={item.id}
                  type="button"
                  onDoubleClick={() => sertachUIBridge.desktopOpen(item.path)}
                  onContextMenu={(e) => {
                    e.preventDefault();
                    e.stopPropagation();
                    onOpenItemMenu(item, e.clientX, e.clientY);
                  }}
                  className="flex w-full items-center gap-2.5 rounded-[10px] px-2 py-1.5 text-left transition-colors hover:bg-white/10"
                >
                  {item.iconDataUrl ? (
                    <img
                      src={item.iconDataUrl}
                      alt=""
                      draggable={false}
                      className="h-5 w-5 shrink-0 object-contain"
                    />
                  ) : item.kind === 'folder' ? (
                    <span className="flex h-5 w-5 shrink-0 items-center justify-center rounded bg-sky-400/20 text-[10px] font-bold text-sky-300">
                      ■
                    </span>
                  ) : (
                    <FileText className="h-4 w-4 shrink-0 text-white/75" />
                  )}
                  <span className="truncate text-[12px] font-medium text-white/92">
                    {item.name}
                  </span>
                </button>
              ))}
            </div>
          )}

          <button
            type="button"
            onClick={() => setOverflowOpen((v) => !v)}
            className="flex items-center gap-1.5 rounded-full border border-white/14 bg-[#16171C]/92 px-3 py-1.5 text-[11.5px] font-semibold text-white/90 shadow-lg backdrop-blur-md transition-all hover:bg-[#1E2028] hover:text-white"
          >
            <Layers className="h-3.5 w-3.5 text-sky-300" />
            <span>
              {tr(locale, 'desktop.overflowMore').replace('{0}', String(overflowItems.length))}
            </span>
            <ChevronUp
              className={`h-3.5 w-3.5 text-white/60 transition-transform duration-150 ${
                overflowOpen ? 'rotate-180' : ''
              }`}
            />
          </button>
        </div>
      )}
    </div>
  );
});
