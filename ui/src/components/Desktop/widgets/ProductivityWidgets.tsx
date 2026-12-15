import { useEffect, useState, type CSSProperties } from 'react';
import { Check, Pause, Play, Plus, RefreshCw, Timer as TimerIcon, X } from 'lucide-react';
import { harmonyBridge } from '../../../bridge/harmonyBridge';
import type { TimerState, UiLocaleBundle } from '../../../bridge/types';
import { tr } from '../../../i18n/i18n';
import { MATTE_OBSIDIAN_STYLE } from './widgetRegistry';

// 17. Matte Editorial Notebook Tasks & Notes (330×158)
interface TodoTaskItem {
  id: string;
  text: string;
  done: boolean;
}

const TASKS_STORAGE_KEY = 'harmonyshell_widget_tasks_v1';
const NOTE_STORAGE_KEY = 'harmonyshell_quick_note';

export function TasksNotesWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [tab, setTab] = useState<'tasks' | 'notes'>('tasks');
  const [draft, setDraft] = useState('');
  const [tasks, setTasks] = useState<TodoTaskItem[]>(() => {
    try {
      const raw = localStorage.getItem(TASKS_STORAGE_KEY);
      if (raw) {
        const parsed = JSON.parse(raw);
        if (Array.isArray(parsed)) return parsed as TodoTaskItem[];
      }
    } catch {
      // Ignore
    }
    return [];
  });
  const [note, setNote] = useState<string>(() => {
    try {
      return localStorage.getItem(NOTE_STORAGE_KEY) ?? '';
    } catch {
      return '';
    }
  });

  const persistTasks = (next: TodoTaskItem[]) => {
    setTasks(next);
    try {
      localStorage.setItem(TASKS_STORAGE_KEY, JSON.stringify(next));
    } catch {
      // Ignore
    }
  };

  const addTask = () => {
    const clean = draft.trim();
    if (!clean) return;
    const item: TodoTaskItem = {
      id: `${Date.now()}_${Math.random().toString(36).slice(2, 6)}`,
      text: clean,
      done: false,
    };
    persistTasks([item, ...tasks].slice(0, 30));
    setDraft('');
  };

  const toggleTask = (id: string) =>
    persistTasks(tasks.map((t) => (t.id === id ? { ...t, done: !t.done } : t)));
  const deleteTask = (id: string) => persistTasks(tasks.filter((t) => t.id !== id));

  const handleNoteChange = (val: string) => {
    setNote(val);
    try {
      localStorage.setItem(NOTE_STORAGE_KEY, val);
    } catch {
      // Ignore
    }
  };

  const remainingCount = tasks.filter((t) => !t.done).length;

  return (
    <section
      aria-label={tr(locale, 'widgets.notesWidgetAria')}
      style={MATTE_OBSIDIAN_STYLE}
      className="flex h-[158px] w-[330px] flex-col overflow-hidden rounded-[26px] text-white"
    >
      <div className="h-[3px] w-full bg-[#FF9F0A]" aria-hidden="true" />
      <div className="flex items-center justify-between gap-2 border-b border-white/7 bg-[#1A1C22] px-4 py-2">
        <div className="flex items-center gap-2 text-[12px] font-semibold text-white/95">
          <span>
            {tab === 'tasks' ? tr(locale, 'widgets.tasksTab') : tr(locale, 'widgets.notesTab')}
          </span>
          {tab === 'tasks' && remainingCount > 0 && (
            <span className="rounded-full bg-[#FF9F0A]/22 px-1.5 py-0.2 text-[10px] font-bold text-[#FFD68A] tabular-nums">
              {remainingCount}
            </span>
          )}
        </div>

        <div className="flex items-center rounded-full bg-[#111216] p-0.5 text-[10.5px] ring-1 ring-white/8">
          <button
            type="button"
            onClick={() => setTab('tasks')}
            className={`rounded-full px-2.5 py-0.5 font-medium transition-colors ${
              tab === 'tasks' ? 'bg-[#262932] text-white' : 'text-white/55 hover:text-white'
            }`}
          >
            {tr(locale, 'widgets.tasksTab')}
          </button>
          <button
            type="button"
            onClick={() => setTab('notes')}
            className={`rounded-full px-2.5 py-0.5 font-medium transition-colors ${
              tab === 'notes' ? 'bg-[#262932] text-white' : 'text-white/55 hover:text-white'
            }`}
          >
            {tr(locale, 'widgets.notesTab')}
          </button>
        </div>
      </div>

      {tab === 'tasks' ? (
        <div className="flex min-h-0 flex-1 flex-col px-3.5 pt-2 pb-2.5">
          <div className="flex items-center gap-1.5 border-b border-white/8 pb-1.5">
            <input
              type="text"
              value={draft}
              onChange={(e) => setDraft(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter') {
                  e.preventDefault();
                  addTask();
                }
              }}
              placeholder={tr(locale, 'widgets.taskPlaceholder')}
              aria-label={tr(locale, 'widgets.taskPlaceholder')}
              className="h-[24px] min-w-0 flex-1 bg-transparent px-1 text-[12px] text-white placeholder-white/38 outline-none"
            />
            <button
              type="button"
              onClick={addTask}
              aria-label={tr(locale, 'widgets.taskAdd')}
              className="flex h-[22px] w-[22px] shrink-0 items-center justify-center rounded-full bg-[#22252D] text-white/90 ring-1 ring-white/8 transition-colors hover:bg-[#FF9F0A] hover:text-slate-950"
            >
              <Plus className="h-3.5 w-3.5" />
            </button>
          </div>

          <div
            data-no-drag="true"
            className="mt-1 min-h-0 flex-1 divide-y divide-white/6 overflow-y-auto pr-1 text-[12px] [&::-webkit-scrollbar]:w-1 [&::-webkit-scrollbar-thumb]:rounded-full [&::-webkit-scrollbar-thumb]:bg-white/18 [&::-webkit-scrollbar-track]:bg-transparent"
          >
            {tasks.length === 0 ? (
              <div className="flex h-full items-center justify-center text-[11px] text-white/35">
                {tr(locale, 'widgets.tasksEmpty')}
              </div>
            ) : (
              tasks.map((t) => (
                <div key={t.id} className="group/row flex items-center gap-2.5 py-1.5">
                  <button
                    type="button"
                    onClick={() => toggleTask(t.id)}
                    aria-label={t.text}
                    className={`flex h-4 w-4 shrink-0 items-center justify-center rounded-full border transition-colors ${
                      t.done
                        ? 'border-[#30D158] bg-[#30D158] text-slate-950'
                        : 'border-white/32 hover:border-[#FF9F0A]'
                    }`}
                  >
                    {t.done && <Check className="h-2.5 w-2.5 stroke-[3]" />}
                  </button>
                  <span
                    onClick={() => toggleTask(t.id)}
                    className={`min-w-0 flex-1 cursor-pointer truncate ${
                      t.done ? 'text-white/35 line-through' : 'text-white/92'
                    }`}
                  >
                    {t.text}
                  </span>
                  <button
                    type="button"
                    onClick={() => deleteTask(t.id)}
                    aria-label={tr(locale, 'widgets.taskDelete')}
                    className="flex h-4 w-4 shrink-0 items-center justify-center rounded-full text-white/40 opacity-0 transition-opacity group-hover/row:opacity-100 hover:bg-white/10 hover:text-rose-300"
                  >
                    <X className="h-3 w-3" />
                  </button>
                </div>
              ))
            )}
          </div>
        </div>
      ) : (
        <textarea
          value={note}
          onChange={(e) => handleNoteChange(e.target.value)}
          placeholder={tr(locale, 'widgets.notesPlaceholder')}
          aria-label={tr(locale, 'widgets.notesAria')}
          className="h-full w-full resize-none bg-transparent px-4 py-2.5 text-[12px] leading-relaxed text-white/92 placeholder-white/38 outline-none [&::-webkit-scrollbar]:w-1 [&::-webkit-scrollbar-thumb]:rounded-full [&::-webkit-scrollbar-thumb]:bg-white/18 [&::-webkit-scrollbar-track]:bg-transparent"
        />
      )}
    </section>
  );
}

// 18. Classic Buttercream Yellow Sticky Note (158×158)
const STICKY_KEY = 'harmonyshell_sticky_note_v1';

export function StickyNoteWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [text, setText] = useState<string>(() => {
    try {
      return localStorage.getItem(STICKY_KEY) ?? '';
    } catch {
      return '';
    }
  });

  const handleChange = (val: string) => {
    setText(val);
    try {
      localStorage.setItem(STICKY_KEY, val);
    } catch {
      // Ignore
    }
  };

  const style: CSSProperties = {
    backgroundImage: 'linear-gradient(155deg, #FEF08A 0%, #FDE047 100%)',
    boxShadow: 'inset 0 1px 0 rgba(255,255,255,0.65), 0 16px 32px rgba(0,0,0,0.3)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.stickyNote.title')}
      style={style}
      className="relative flex h-[158px] w-[158px] flex-col overflow-hidden rounded-[26px] text-amber-950"
    >
      <div className="flex items-center justify-between border-b border-amber-900/12 px-3.5 py-2">
        <span className="text-[10.5px] font-bold tracking-[0.04em] text-amber-900/75 uppercase">
          {tr(locale, 'widgetLib.stickyNote.title')}
        </span>
      </div>
      <textarea
        value={text}
        onChange={(e) => handleChange(e.target.value)}
        placeholder={tr(locale, 'widgets.notesPlaceholder')}
        aria-label={tr(locale, 'widgetLib.stickyNote.title')}
        className="flex-1 resize-none bg-transparent px-3.5 py-2 text-[12px] leading-snug font-medium text-amber-950 placeholder-amber-900/45 outline-none [&::-webkit-scrollbar]:w-1 [&::-webkit-scrollbar-thumb]:rounded-full [&::-webkit-scrollbar-thumb]:bg-amber-900/25"
      />
      <div
        aria-hidden="true"
        className="pointer-events-none absolute right-0 bottom-0 h-5 w-5 rounded-tl-[12px] bg-amber-900/12"
      />
    </section>
  );
}

// 19. Tactile 36-Segment LED Timer Widget (158×158)
function formatTimerClock(seconds: number): string {
  const safe = Math.max(0, Math.ceil(seconds));
  const hrs = Math.floor(safe / 3600);
  const mins = Math.floor((safe % 3600) / 60);
  const secs = safe % 60;
  if (hrs > 0) {
    return `${hrs}:${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
  }
  return `${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
}

export function TimerWidget({
  timer,
  locale,
}: {
  timer?: TimerState;
  locale?: UiLocaleBundle;
}) {
  const isActive = Boolean(timer?.isActive);
  const isPaused = Boolean(timer?.isPaused);
  const isFinished = Boolean(timer?.isFinished);
  const totalSec = timer?.totalSeconds ?? 0;
  const remSec = timer?.remainingSeconds ?? 0;
  const fraction = totalSec > 0 ? Math.max(0, Math.min(1, remSec / totalSec)) : 0;

  const totalSegments = 36;
  const litSegments = isFinished ? totalSegments : Math.round(fraction * totalSegments);

  return (
    <section
      aria-label={tr(locale, 'widgets.timerAria')}
      style={MATTE_OBSIDIAN_STYLE}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex items-center justify-between text-[11px] font-semibold">
        <div className="flex items-center gap-1.5 text-white/90">
          <TimerIcon className="h-3.5 w-3.5 text-[#FF9F0A]" aria-hidden="true" />
          <span className="truncate">{tr(locale, 'timer.title')}</span>
        </div>
        {isActive && (
          <span className="text-[9.5px] font-semibold text-[#FF9F0A]">
            {isFinished
              ? tr(locale, 'timer.finished')
              : isPaused
                ? tr(locale, 'timer.paused')
                : '●'}
          </span>
        )}
      </div>

      {!isActive ? (
        <div className="grid grid-cols-2 gap-1.5 pt-1">
          {[1, 5, 15, 25].map((mins) => (
            <button
              key={mins}
              type="button"
              onClick={() => harmonyBridge.timerStart(mins)}
              className="group/btn flex h-[48px] flex-col items-center justify-center rounded-[14px] bg-[#1C1E24] ring-1 ring-white/7 transition-colors hover:bg-[#2A251B] hover:ring-[#FF9F0A]/50 active:scale-[0.97]"
            >
              <span className="text-[17px] leading-none font-bold text-white tabular-nums group-hover/btn:text-[#FFD68A]">
                {mins}
              </span>
              <span className="mt-0.5 text-[9.5px] font-medium text-white/48 group-hover/btn:text-[#FFD68A]/85">
                {tr(locale, 'timer.minShort', mins).replace(String(mins), '').trim() || 'm'}
              </span>
            </button>
          ))}
        </div>
      ) : (
        <div className="flex flex-1 flex-col items-center justify-between pt-0.5">
          <div className="relative flex h-[84px] w-[84px] items-center justify-center">
            <svg viewBox="0 0 84 84" className="h-full w-full" aria-hidden="true">
              {Array.from({ length: totalSegments }, (_, idx) => {
                const deg = idx * (360 / totalSegments);
                const lit = idx < litSegments;
                return (
                  <line
                    key={idx}
                    x1="42"
                    y1="5"
                    x2="42"
                    y2="10.5"
                    stroke={lit ? '#FF9F0A' : 'rgba(255,255,255,0.12)'}
                    strokeWidth="2.1"
                    strokeLinecap="round"
                    transform={`rotate(${deg} 42 42)`}
                  />
                );
              })}
            </svg>
            <div className="absolute flex flex-col items-center">
              <span className="text-[17.5px] leading-none font-bold text-white tabular-nums">
                {isFinished ? '00:00' : formatTimerClock(remSec)}
              </span>
            </div>
          </div>

          <div className="flex w-full items-center gap-1.5">
            {!isFinished && (
              <>
                <button
                  type="button"
                  onClick={() => harmonyBridge.timerTogglePause()}
                  aria-label={isPaused ? tr(locale, 'timer.resume') : tr(locale, 'timer.pause')}
                  className="flex h-[26px] flex-1 items-center justify-center rounded-full bg-[#FF9F0A]/22 text-[#FFD68A] ring-1 ring-[#FF9F0A]/30 transition-colors hover:bg-[#FF9F0A]/35"
                >
                  {isPaused ? <Play className="h-3.5 w-3.5" /> : <Pause className="h-3.5 w-3.5" />}
                </button>
                <button
                  type="button"
                  onClick={() => harmonyBridge.timerAddMinutes(1)}
                  className="flex h-[26px] items-center justify-center rounded-full bg-[#202229] px-2.5 text-[10.5px] font-semibold text-white/88 ring-1 ring-white/8 transition-colors hover:bg-[#2B2E38]"
                >
                  {tr(locale, 'timer.addOneMin')}
                </button>
              </>
            )}
            <button
              type="button"
              onClick={() =>
                isFinished ? harmonyBridge.timerDismiss() : harmonyBridge.timerCancel()
              }
              aria-label={isFinished ? tr(locale, 'timer.dismiss') : tr(locale, 'timer.cancel')}
              className={`flex h-[26px] items-center justify-center rounded-full text-[10.5px] font-semibold transition-colors ${
                isFinished
                  ? 'flex-1 bg-[#FF9F0A] text-slate-950 hover:bg-[#FFB340]'
                  : 'w-[26px] bg-[#202229] text-white/75 ring-1 ring-white/8 hover:bg-rose-500/32 hover:text-rose-200'
              }`}
            >
              {isFinished ? tr(locale, 'timer.dismiss') : <X className="h-3.5 w-3.5" />}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}

// 20. Vibrant Violet 7-Day Habit Streak Tracker (330×158)
interface HabitRow {
  id: string;
  name: string;
  days: boolean[]; // 7 slots (Mon..Sun)
}

const HABITS_KEY = 'harmonyshell_habits_v1';

export function HabitTrackerWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [habits, setHabits] = useState<HabitRow[]>(() => {
    try {
      const raw = localStorage.getItem(HABITS_KEY);
      if (raw) {
        const parsed = JSON.parse(raw);
        if (Array.isArray(parsed) && parsed.length > 0) return parsed as HabitRow[];
      }
    } catch {
      // Ignore
    }
    return [
      { id: 'h1', name: tr(locale, 'widgets.habit1'), days: [true, true, false, false, false, false, false] },
      { id: 'h2', name: tr(locale, 'widgets.habit2'), days: [true, false, false, false, false, false, false] },
      { id: 'h3', name: tr(locale, 'widgets.habit3'), days: [false, false, false, false, false, false, false] },
    ];
  });

  const persist = (next: HabitRow[]) => {
    setHabits(next);
    try {
      localStorage.setItem(HABITS_KEY, JSON.stringify(next));
    } catch {
      // Ignore
    }
  };

  const toggleDay = (rowId: string, dayIdx: number) => {
    persist(
      habits.map((h) =>
        h.id === rowId
          ? { ...h, days: h.days.map((d, i) => (i === dayIdx ? !d : d)) }
          : h
      )
    );
  };

  const renameHabit = (rowId: string, nextName: string) => {
    persist(habits.map((h) => (h.id === rowId ? { ...h, name: nextName } : h)));
  };

  const style: CSSProperties = {
    backgroundImage: 'linear-gradient(150deg, #5B21B6 0%, #2E1065 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.18), 0 16px 34px rgba(0,0,0,0.4)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.habitTracker.title')}
      style={style}
      className="flex h-[158px] w-[330px] flex-col justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex items-center justify-between text-[11px] font-bold text-violet-100/90">
        <span>{tr(locale, 'widgetLib.habitTracker.title')}</span>
        <span className="text-[10px] font-medium text-violet-200/70">7D</span>
      </div>

      <div className="flex flex-1 flex-col justify-around pt-1">
        {habits.map((row) => (
          <div key={row.id} className="flex items-center justify-between gap-2">
            <input
              type="text"
              value={row.name}
              onChange={(e) => renameHabit(row.id, e.target.value)}
              className="w-[110px] truncate rounded bg-transparent px-1 text-[11.5px] font-semibold text-white outline-none focus:bg-black/25"
            />
            <div className="flex items-center gap-1.5">
              {row.days.map((done, dIdx) => (
                <button
                  key={dIdx}
                  type="button"
                  onClick={() => toggleDay(row.id, dIdx)}
                  aria-label={`${row.name} day ${dIdx + 1}`}
                  className={`flex h-5 w-5 items-center justify-center rounded-full border transition-all ${
                    done
                      ? 'border-emerald-300 bg-emerald-400 text-slate-950 shadow-[0_0_8px_rgba(52,211,153,0.45)]'
                      : 'border-white/25 bg-black/20 hover:border-white/60'
                  }`}
                >
                  {done && <Check className="h-3 w-3 stroke-[3]" />}
                </button>
              ))}
            </div>
          </div>
        ))}
      </div>
    </section>
  );
}

// 21. Apple Mini Calculator Widget (158×158)
export function CalculatorWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [display, setDisplay] = useState('0');
  const [acc, setAcc] = useState<number | null>(null);
  const [op, setOp] = useState<string | null>(null);
  const [resetNext, setResetNext] = useState(false);

  const pressDigit = (d: string) => {
    if (resetNext) {
      setDisplay(d === '.' ? '0.' : d);
      setResetNext(false);
      return;
    }
    if (d === '.' && display.includes('.')) return;
    setDisplay((prev) => (prev === '0' && d !== '.' ? d : `${prev}${d}`.slice(0, 9)));
  };

  const applyOp = (nextOp: string | null) => {
    const cur = Number(display) || 0;
    let res = cur;
    if (acc !== null && op) {
      if (op === '+') res = acc + cur;
      else if (op === '-') res = acc - cur;
      else if (op === '×') res = acc * cur;
      else if (op === '÷') res = cur === 0 ? 0 : acc / cur;
      res = Math.round(res * 1e6) / 1e6;
      setDisplay(String(res).slice(0, 9));
    }
    setAcc(nextOp ? res : null);
    setOp(nextOp);
    setResetNext(true);
  };

  const clearAll = () => {
    setDisplay('0');
    setAcc(null);
    setOp(null);
    setResetNext(false);
  };

  const buttons = [
    ['7', '8', '9', '÷'],
    ['4', '5', '6', '×'],
    ['1', '2', '3', '-'],
    ['C', '0', '=', '+'],
  ];

  return (
    <section
      aria-label={tr(locale, 'widgetLib.calculator.title')}
      style={MATTE_OBSIDIAN_STYLE}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-2.5 text-white"
    >
      <div className="flex h-[28px] items-center justify-end rounded-[10px] bg-[#0C0D10] px-2.5">
        <span className="truncate text-[17px] font-bold text-white tabular-nums">{display}</span>
      </div>

      <div className="grid grid-cols-4 gap-1 pt-1">
        {buttons.flat().map((key) => {
          const isOp = key === '÷' || key === '×' || key === '-' || key === '+' || key === '=';
          const isClear = key === 'C';
          return (
            <button
              key={key}
              type="button"
              onClick={() => {
                if (isClear) clearAll();
                else if (key === '=') applyOp(null);
                else if (isOp) applyOp(key);
                else pressDigit(key);
              }}
              className={`flex h-[24px] items-center justify-center rounded-[7px] text-[12px] font-bold transition-transform active:scale-95 ${
                isOp
                  ? 'bg-[#FF9F0A] text-slate-950 hover:bg-[#FFB340]'
                  : isClear
                    ? 'bg-[#3A3D4A] text-white hover:bg-[#494D5C]'
                    : 'bg-[#22242C] text-white hover:bg-[#2C2F3A]'
              }`}
            >
              {key}
            </button>
          );
        })}
      </div>
    </section>
  );
}

// 22. Apple Stocks / Finance Style Currency Widget (158×158)
interface TickerSeries {
  rate: number;
  deltaPct: number;
  history: number[];
}

interface FinanceRatesCache {
  target: string;
  series: Record<'USD' | 'EUR' | 'GBP' | 'TRY', TickerSeries>;
  fetchedAtMs: number;
}

const RATES_KEY = 'harmonyshell_finance_v2';
const TARGET_CURRENCIES = ['TRY', 'USD', 'EUR'] as const;

function StocksMiniChart({
  values,
  positive,
}: {
  values: number[];
  positive: boolean;
}) {
  const pts = values.length >= 2 ? values : [1, 1];
  const min = Math.min(...pts);
  const max = Math.max(...pts);
  const span = max - min || 1;
  const w = 36;
  const h = 15;

  const coords = pts.map((v, idx) => {
    const x = (idx / (pts.length - 1)) * w;
    const y = 2 + (h - 4) * (1 - (v - min) / span);
    return `${x.toFixed(1)},${y.toFixed(1)}`;
  });

  const color = positive ? '#30D158' : '#FF453A';
  return (
    <svg viewBox={`0 0 ${w} ${h}`} className="h-[15px] w-[36px] shrink-0" aria-hidden="true">
      <line
        x1="0"
        y1={h / 2}
        x2={w}
        y2={h / 2}
        stroke="rgba(255,255,255,0.18)"
        strokeDasharray="1.5 2"
        strokeWidth="0.7"
      />
      <polyline
        fill="none"
        stroke={color}
        strokeWidth="1.55"
        strokeLinecap="round"
        strokeLinejoin="round"
        points={coords.join(' ')}
      />
    </svg>
  );
}

export function CurrencyWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [targetIdx, setTargetIdx] = useState(0);
  const [spinDeg, setSpinDeg] = useState(0);
  const [refreshing, setRefreshing] = useState(false);
  const targetCur = TARGET_CURRENCIES[targetIdx % TARGET_CURRENCIES.length];
  const [cache, setCache] = useState<FinanceRatesCache>(() => {
    try {
      const raw = localStorage.getItem(RATES_KEY);
      if (raw) return JSON.parse(raw) as FinanceRatesCache;
    } catch {
      // Ignore
    }
    return {
      target: 'TRY',
      series: {
        USD: { rate: 35.12, deltaPct: 0.24, history: [34.88, 34.91, 34.95, 35.02, 35.04, 35.12] },
        EUR: { rate: 36.85, deltaPct: -0.14, history: [36.98, 36.92, 36.95, 36.89, 36.9, 36.85] },
        GBP: { rate: 44.32, deltaPct: 0.31, history: [44.05, 44.1, 44.15, 44.18, 44.18, 44.32] },
        TRY: { rate: 0.0285, deltaPct: -0.24, history: [0.0287, 0.0286, 0.0286, 0.0285, 0.0285, 0.0285] },
      },
      fetchedAtMs: 0,
    };
  });

  const fetchRates = async (cur: string) => {
    try {
      const end = new Date();
      const start = new Date();
      start.setDate(end.getDate() - 12);
      const fmt = (d: Date) => d.toISOString().slice(0, 10);

      // Frankfurter.dev returns real ECB daily series in a single tiny request
      const res = await fetch(
        `https://api.frankfurter.dev/v1/${fmt(start)}..${fmt(end)}?symbols=USD,GBP,TRY`
      );
      if (res.ok) {
        const json = (await res.json()) as {
          rates?: Record<string, Record<string, number>>;
        };
        const entries = Object.entries(json.rates ?? {}).sort(([a], [b]) => a.localeCompare(b));
        if (entries.length >= 2) {
          const calcRate = (dayRates: Record<string, number>, code: 'USD' | 'EUR' | 'GBP' | 'TRY'): number => {
            const targetInEur = cur === 'EUR' ? 1 : dayRates[cur] ?? 1;
            const srcInEur = code === 'EUR' ? 1 : dayRates[code] ?? 1;
            return targetInEur / srcInEur;
          };

          const buildSeries = (code: 'USD' | 'EUR' | 'GBP' | 'TRY'): TickerSeries => {
            const hist = entries.slice(-8).map(([, dr]) => calcRate(dr, code));
            const latest = hist[hist.length - 1] ?? 1;
            const prev = hist[hist.length - 2] ?? latest;
            const deltaPct = prev > 0 ? ((latest - prev) / prev) * 100 : 0;
            return { rate: latest, deltaPct, history: hist };
          };

          const next: FinanceRatesCache = {
            target: cur,
            series: {
              USD: buildSeries('USD'),
              EUR: buildSeries('EUR'),
              GBP: buildSeries('GBP'),
              TRY: buildSeries('TRY'),
            },
            fetchedAtMs: Date.now(),
          };
          setCache(next);
          try {
            localStorage.setItem(RATES_KEY, JSON.stringify(next));
          } catch {
            // Ignore
          }
          return;
        }
      }

      // Secondary fallback if Frankfurter is unreachable
      const erRes = await fetch(`https://open.er-api.com/v6/latest/${cur}`);
      if (!erRes.ok) return;
      const erJson = (await erRes.json()) as { rates?: Record<string, number> };
      const r = erJson.rates;
      if (!r) return;
      const wrap = (val: number): TickerSeries => ({ rate: val, deltaPct: 0, history: [val, val] });
      const next: FinanceRatesCache = {
        target: cur,
        series: {
          USD: wrap(r.USD ? 1 / r.USD : cache.series.USD.rate),
          EUR: wrap(r.EUR ? 1 / r.EUR : cache.series.EUR.rate),
          GBP: wrap(r.GBP ? 1 / r.GBP : cache.series.GBP.rate),
          TRY: wrap(r.TRY ? 1 / r.TRY : cache.series.TRY.rate),
        },
        fetchedAtMs: Date.now(),
      };
      setCache(next);
      try {
        localStorage.setItem(RATES_KEY, JSON.stringify(next));
      } catch {
        // Ignore
      }
    } catch {
      // Keep cached rates offline
    }
  };

  const handleRefresh = async () => {
    setSpinDeg((d) => d + 360);
    setRefreshing(true);
    try {
      await fetchRates(targetCur);
    } finally {
      setRefreshing(false);
    }
  };

  useEffect(() => {
    const stale = Date.now() - cache.fetchedAtMs > 6 * 3600 * 1000 || cache.target !== targetCur;
    if (stale) {
      void fetchRates(targetCur);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [targetCur]);

  const displayCodes = (['USD', 'EUR', 'GBP', 'TRY'] as const)
    .filter((c) => c !== targetCur)
    .slice(0, 3);

  return (
    <section
      aria-label={tr(locale, 'widgetLib.currency.title')}
      style={MATTE_OBSIDIAN_STYLE}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-3 text-white"
    >
      {/* Top Apple Stocks header bar */}
      <div className="flex items-center justify-between px-0.5">
        <button
          type="button"
          onClick={() => setTargetIdx((i) => (i + 1) % TARGET_CURRENCIES.length)}
          className="text-[10.5px] font-bold tracking-[0.03em] text-white/88 transition-colors hover:text-white"
        >
          {targetCur}
        </button>

        <button
          type="button"
          onClick={() => void handleRefresh()}
          aria-label={tr(locale, 'common.refresh')}
          className="flex h-4.5 w-4.5 items-center justify-center rounded-full bg-white/8 text-white/60 transition-all duration-150 hover:bg-white/16 hover:text-white active:scale-90"
        >
          <RefreshCw
            style={{ transform: `rotate(${spinDeg}deg)` }}
            className={`h-2.5 w-2.5 transition-transform duration-500 ease-out ${
              refreshing ? 'text-white' : ''
            }`}
          />
        </button>
      </div>

      {/* 3 Apple Stocks Ticker Rows */}
      <div className="flex flex-1 flex-col justify-between divide-y divide-white/8 pt-1">
        {displayCodes.map((code) => {
          const item = cache.series[code];
          const positive = item.deltaPct >= 0;
          const sign = positive ? '+' : '';
          return (
            <div key={code} className="flex items-center justify-between gap-1.5 py-1.5">
              <div className="min-w-[34px]">
                <div className="text-[11.5px] leading-none font-bold text-white">{code}</div>
                <div className="mt-0.5 text-[8.5px] font-medium text-white/42">/{targetCur}</div>
              </div>

              <StocksMiniChart values={item.history} positive={positive} />

              <div className="flex flex-col items-end tabular-nums">
                <span className="text-[11px] leading-none font-semibold text-white">
                  {item.rate >= 10 ? item.rate.toFixed(2) : item.rate.toFixed(3)}
                </span>
                <span
                  className={`mt-1 rounded-[4px] px-1 py-[1px] text-[8.5px] leading-none font-bold text-white ${
                    positive ? 'bg-[#30D158]' : 'bg-[#FF453A]'
                  }`}
                >
                  {sign}
                  {item.deltaPct.toFixed(2)}%
                </span>
              </div>
            </div>
          );
        })}
      </div>
    </section>
  );
}
