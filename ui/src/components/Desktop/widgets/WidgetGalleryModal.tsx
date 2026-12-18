import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import {
  Calendar,
  Check,
  Clock,
  Cpu,
  Image,
  LayoutGrid,
  Plus,
  RotateCcw,
  Search,
  Sparkles,
  X,
} from 'lucide-react';
import { sertachUIBridge } from '../../../bridge/sertachUIBridge';
import type { UiLocaleBundle } from '../../../bridge/types';
import { tr } from '../../../i18n/i18n';
import {
  WIDGET_CATALOG,
  type WidgetCategory,
  type WidgetId,
  type WidgetMeta,
} from './widgetRegistry';

const CATEGORIES: Array<{ id: WidgetCategory; key: string; icon: typeof LayoutGrid }> = [
  { id: 'all', key: 'widgetLib.cat.all', icon: LayoutGrid },
  { id: 'time', key: 'widgetLib.cat.time', icon: Clock },
  { id: 'calendar', key: 'widgetLib.cat.calendar', icon: Calendar },
  { id: 'system', key: 'widgetLib.cat.system', icon: Cpu },
  { id: 'productivity', key: 'widgetLib.cat.productivity', icon: Sparkles },
  { id: 'media', key: 'widgetLib.cat.media', icon: Image },
];

const PREVIEW_SCALE = 0.76;

export function WidgetGalleryModal({
  open,
  activeIds,
  locale,
  canFitWidget,
  renderWidgetPreview,
  onClose,
}: {
  open: boolean;
  activeIds: string[];
  locale?: UiLocaleBundle;
  canFitWidget?: (id: WidgetId) => boolean;
  renderWidgetPreview: (id: WidgetId) => ReactNode;
  onClose: () => void;
}) {
  const [category, setCategory] = useState<WidgetCategory>('all');
  const [query, setQuery] = useState('');
  const [fullWarning, setFullWarning] = useState(false);
  const warningTimerRef = useRef<number | null>(null);

  useEffect(() => {
    return () => {
      if (warningTimerRef.current != null) window.clearTimeout(warningTimerRef.current);
    };
  }, []);

  const triggerFullWarning = () => {
    setFullWarning(true);
    if (warningTimerRef.current != null) window.clearTimeout(warningTimerRef.current);
    warningTimerRef.current = window.setTimeout(() => setFullWarning(false), 2600);
  };

  const activeSet = useMemo(
    () => new Set(activeIds.map((x) => x.toLowerCase())),
    [activeIds]
  );

  const filtered = useMemo(() => {
    const q = query.trim().toLocaleLowerCase();
    return WIDGET_CATALOG.filter((w) => {
      if (category !== 'all' && w.category !== category) return false;
      if (!q) return true;
      const title = tr(locale, w.titleKey).toLocaleLowerCase();
      return title.includes(q) || w.id.includes(q);
    });
  }, [category, query, locale]);

  // Split 1x1 and 2x1 so every row aligns cleanly without orphan holes
  const smallWidgets = useMemo(
    () => filtered.filter((w) => w.sizeTag === '1×1'),
    [filtered]
  );
  const wideWidgets = useMemo(
    () => filtered.filter((w) => w.sizeTag === '2×1'),
    [filtered]
  );

  if (!open) return null;

  const renderItem = (meta: WidgetMeta) => {
    const isAdded = activeSet.has(meta.id);
    const scaledW = Math.round(meta.width * PREVIEW_SCALE);
    const scaledH = Math.round(meta.height * PREVIEW_SCALE);

    return (
      <button
        key={meta.id}
        type="button"
        onClick={() => {
          if (!isAdded && canFitWidget && !canFitWidget(meta.id)) {
            triggerFullWarning();
            return;
          }
          setFullWarning(false);
          sertachUIBridge.widgetToggle(meta.id as WidgetId);
        }}
        className="group flex flex-col items-center text-center outline-none"
      >
        <div
          style={{ width: scaledW, height: scaledH }}
          className="relative transition-transform duration-150 ease-out group-hover:scale-[1.04]"
        >
          <div
            className="pointer-events-none select-none"
            style={{
              width: meta.width,
              height: meta.height,
              transform: `scale(${PREVIEW_SCALE})`,
              transformOrigin: 'top left',
            }}
          >
            {renderWidgetPreview(meta.id)}
          </div>

          <span
            aria-hidden="true"
            className={`absolute -top-1.5 -right-1.5 z-20 flex h-5.5 w-5.5 items-center justify-center rounded-full shadow-md transition-all duration-150 ${
              isAdded
                ? 'bg-[#30D158] text-slate-950 ring-2 ring-[#16171C] group-hover:bg-rose-500 group-hover:text-white'
                : 'bg-white text-slate-950 opacity-0 ring-2 ring-[#16171C] group-hover:opacity-100'
            }`}
          >
            {isAdded ? (
              <>
                <Check className="h-3 w-3 stroke-[3] group-hover:hidden" />
                <X className="hidden h-3 w-3 stroke-[3] group-hover:block" />
              </>
            ) : (
              <Plus className="h-3 w-3 stroke-[3]" />
            )}
          </span>
        </div>

        <span className="mt-2 max-w-full truncate text-[11.5px] font-medium text-white/82 transition-colors group-hover:text-white">
          {tr(locale, meta.titleKey)}
        </span>
      </button>
    );
  };

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-label={tr(locale, 'widgetLib.modalTitle')}
      onPointerDown={(e) => e.stopPropagation()}
      onContextMenu={(e) => e.stopPropagation()}
      className="fixed inset-0 z-50 flex items-center justify-center bg-transparent p-6"
      onClick={onClose}
    >
      <div
        onClick={(e) => e.stopPropagation()}
        className="flex h-[548px] max-h-[80vh] w-[828px] max-w-[92vw] overflow-hidden rounded-[20px] border border-white/12 bg-[#16171C]/96 text-white shadow-[0_30px_80px_rgba(0,0,0,0.62)] backdrop-blur-2xl"
      >
        {/* Left Sidebar: Search + Categories + Reset */}
        <aside className="flex w-[198px] shrink-0 flex-col justify-between border-r border-white/8 bg-[#121318] p-3.5">
          <div className="space-y-3">
            <div className="relative flex items-center">
              <Search className="pointer-events-none absolute left-2.5 h-3.5 w-3.5 text-white/42" />
              <input
                type="text"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder={tr(locale, 'widgetLib.searchPlaceholder')}
                className="h-8 w-full rounded-[9px] bg-white/7 pr-2.5 pl-8 text-[12px] text-white placeholder-white/40 ring-1 ring-white/8 outline-none focus:bg-white/10 focus:ring-white/18"
              />
            </div>

            <nav className="space-y-0.5">
              {CATEGORIES.map((cat) => {
                const Icon = cat.icon;
                const selected = category === cat.id;
                const count =
                  cat.id === 'all'
                    ? WIDGET_CATALOG.length
                    : WIDGET_CATALOG.filter((w) => w.category === cat.id).length;
                return (
                  <button
                    key={cat.id}
                    type="button"
                    onClick={() => setCategory(cat.id)}
                    className={`flex w-full items-center justify-between rounded-[9px] px-2.5 py-2 text-[12px] font-medium transition-colors ${
                      selected
                        ? 'bg-white/14 text-white'
                        : 'text-white/65 hover:bg-white/7 hover:text-white'
                    }`}
                  >
                    <span className="flex min-w-0 items-center gap-2">
                      <Icon className="h-3.5 w-3.5 shrink-0 opacity-80" />
                      <span className="truncate">{tr(locale, cat.key)}</span>
                    </span>
                    <span className="ml-1 text-[10.5px] text-white/42 tabular-nums">{count}</span>
                  </button>
                );
              })}
            </nav>
          </div>

          <button
            type="button"
            onClick={() => sertachUIBridge.widgetResetPositions()}
            className="flex h-8 w-full items-center justify-center gap-1.5 rounded-[9px] bg-white/7 text-[11.5px] font-medium text-white/75 ring-1 ring-white/8 transition-colors hover:bg-white/12 hover:text-white"
          >
            <RotateCcw className="h-3.5 w-3.5" />
            <span>{tr(locale, 'widgetLib.resetBtn')}</span>
          </button>
        </aside>

        {/* Right Showcase Pane: Clean Ordered Grid (Only Widgets + Titles) */}
        <div className="flex min-w-0 flex-1 flex-col">
          <div className="flex items-center justify-between gap-3 px-5 pt-4 pb-2">
            <div className="flex min-w-0 items-center gap-2">
              <h2 className="text-[14.5px] font-bold text-white">
                {tr(locale, CATEGORIES.find((c) => c.id === category)?.key ?? 'widgetLib.modalTitle')}
              </h2>
              <span className="rounded-full bg-white/8 px-2 py-0.5 text-[10.5px] font-semibold text-white/60 tabular-nums">
                {activeSet.size} / {WIDGET_CATALOG.length}
              </span>
              {fullWarning && (
                <span className="truncate rounded-full border border-rose-400/35 bg-rose-500/20 px-2.5 py-0.5 text-[11px] font-medium text-rose-200">
                  {tr(locale, 'widgetLib.desktopFull')}
                </span>
              )}
            </div>

            <button
              type="button"
              onClick={onClose}
              aria-label={tr(locale, 'common.close')}
              className="flex h-7 w-7 items-center justify-center rounded-full bg-white/8 text-white/70 transition-colors hover:bg-white/16 hover:text-white"
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>

          <div className="flex-1 space-y-6 overflow-y-auto px-5 pt-3 pb-6 [&::-webkit-scrollbar]:w-1.5 [&::-webkit-scrollbar-thumb]:rounded-full [&::-webkit-scrollbar-thumb]:bg-white/16">
            {smallWidgets.length > 0 && (
              <div className="grid grid-cols-2 justify-items-center gap-x-4 gap-y-5 sm:grid-cols-4">
                {smallWidgets.map(renderItem)}
              </div>
            )}

            {wideWidgets.length > 0 && (
              <div className="grid grid-cols-1 justify-items-center gap-x-5 gap-y-5 sm:grid-cols-2">
                {wideWidgets.map(renderItem)}
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
