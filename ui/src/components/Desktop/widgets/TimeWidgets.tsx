import { useEffect, useId, useMemo, useState, type CSSProperties } from 'react';
import { Moon, Pencil, Sun } from 'lucide-react';
import type { UiLocaleBundle } from '../../../bridge/types';
import { getLocaleCulture, tr } from '../../../i18n/i18n';
import { MATTE_OBSIDIAN_STYLE } from './widgetRegistry';

// 1. Flip Clock (158×158)
function FlipCardDigit({ value }: { value: string }) {
  return (
    <div
      key={value}
      className="hw-flap-tick relative flex h-[74px] flex-1 items-center justify-center overflow-hidden rounded-[12px] bg-[#1C1E24] ring-1 ring-white/8 shadow-[inset_0_1px_0_rgba(255,255,255,0.09),0_4px_10px_rgba(0,0,0,0.45)]"
    >
      <div className="pointer-events-none absolute inset-x-0 bottom-0 h-1/2 bg-black/18" />
      <span className="relative z-10 text-[40px] leading-none font-bold tracking-[-0.03em] text-[#F8FAFC] tabular-nums">
        {value}
      </span>
      <div className="pointer-events-none absolute inset-x-0 top-1/2 z-20 h-[1.5px] -translate-y-1/2 bg-[#0D0E12]" />
      <span className="pointer-events-none absolute top-1/2 left-0 z-20 h-[6px] w-[3px] -translate-y-1/2 rounded-r-xs bg-[#2C303A]" />
      <span className="pointer-events-none absolute top-1/2 right-0 z-20 h-[6px] w-[3px] -translate-y-1/2 rounded-l-xs bg-[#2C303A]" />
    </div>
  );
}

export function FlipClockWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [now, setNow] = useState(() => new Date());
  const culture = getLocaleCulture(locale);

  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 1000);
    return () => window.clearInterval(id);
  }, []);

  const hh = String(now.getHours()).padStart(2, '0');
  const mm = String(now.getMinutes()).padStart(2, '0');
  const ss = String(now.getSeconds()).padStart(2, '0');

  const dateLine = useMemo(() => {
    try {
      return new Intl.DateTimeFormat(culture, {
        weekday: 'short',
        day: 'numeric',
        month: 'short',
      }).format(now);
    } catch {
      return now.toDateString();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [now.getDate(), now.getMonth(), culture]);

  return (
    <section
      aria-label={tr(locale, 'widgetLib.flipClock.title')}
      style={MATTE_OBSIDIAN_STYLE}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex items-center justify-between px-0.5">
        <span className="text-[11px] font-semibold text-white/75 capitalize">{dateLine}</span>
      </div>

      <div className="flex items-center gap-1.5 px-0.5">
        <FlipCardDigit value={hh} />
        <FlipCardDigit value={mm} />
      </div>

      <div className="flex items-center justify-between px-0.5 text-[10.5px] font-medium">
        <span className="text-white/45">{tr(locale, 'widgets.clockLocal')}</span>
        <span className="font-semibold text-[#FF9F0A] tabular-nums">:{ss}</span>
      </div>
    </section>
  );
}

// 2. High-Contrast Classic White-Dial Analog Clock (158×158)
export function AnalogClockWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [now, setNow] = useState(() => new Date());
  const culture = getLocaleCulture(locale);
  const shadowId = useId().replace(/:/g, '');

  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 1000);
    return () => window.clearInterval(id);
  }, []);

  const sec = now.getSeconds();
  const min = now.getMinutes();
  const hour = now.getHours() % 12;
  const secAngle = sec * 6;
  const minAngle = min * 6 + sec * 0.1;
  const hourAngle = hour * 30 + min * 0.5;

  const dateLine = useMemo(() => {
    try {
      return new Intl.DateTimeFormat(culture, { day: 'numeric', month: 'short' }).format(now);
    } catch {
      return '';
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [now.getDate(), now.getMonth(), culture]);

  return (
    <section
      aria-label={tr(locale, 'widgetLib.analogClock.title')}
      style={MATTE_OBSIDIAN_STYLE}
      className="flex h-[158px] w-[158px] items-center justify-center rounded-[26px] p-2.5"
    >
      <svg viewBox="0 0 140 140" className="h-full w-full" aria-hidden="true">
        <defs>
          <filter id={`sh-${shadowId}`} x="-30%" y="-30%" width="160%" height="160%">
            <feDropShadow dx="0" dy="1" stdDeviation="1.1" floodColor="#000" floodOpacity="0.28" />
          </filter>
        </defs>
        <circle cx="70" cy="70" r="65" fill="#F8FAFC" />
        {Array.from({ length: 60 }, (_, idx) => {
          const isHour = idx % 5 === 0;
          return (
            <line
              key={idx}
              x1="70"
              y1="9"
              x2="70"
              y2={isHour ? 15.2 : 12.2}
              stroke={isHour ? '#0F172A' : '#CBD5E1'}
              strokeWidth={isHour ? '1.8' : '0.9'}
              strokeLinecap="round"
              transform={`rotate(${idx * 6} 70 70)`}
            />
          );
        })}
        {Array.from({ length: 12 }, (_, idx) => {
          const numeral = idx === 0 ? 12 : idx;
          const rad = (idx * 30 * Math.PI) / 180;
          const nx = 70 + 45.5 * Math.sin(rad);
          const ny = 70 - 45.5 * Math.cos(rad);
          return (
            <text
              key={numeral}
              x={nx}
              y={ny}
              textAnchor="middle"
              dominantBaseline="central"
              fill="#0F172A"
              fontSize="10.5"
              fontWeight="700"
            >
              {numeral}
            </text>
          );
        })}
        <text
          x="70"
          y="95"
          textAnchor="middle"
          fill="#64748B"
          fontSize="7.5"
          fontWeight="600"
        >
          {dateLine}
        </text>
        <g transform={`rotate(${hourAngle} 70 70)`} filter={`url(#sh-${shadowId})`}>
          <rect x="67.5" y="34" width="5" height="36" rx="2.5" fill="#0F172A" />
        </g>
        <g transform={`rotate(${minAngle} 70 70)`} filter={`url(#sh-${shadowId})`}>
          <rect x="68.2" y="19" width="3.6" height="51" rx="1.8" fill="#1E293B" />
        </g>
        <g transform={`rotate(${secAngle} 70 70)`}>
          <line
            x1="70"
            y1="82"
            x2="70"
            y2="14"
            stroke="#FF9500"
            strokeWidth="1.35"
            strokeLinecap="round"
          />
          <circle cx="70" cy="70" r="3.4" fill="#FF9500" />
          <circle cx="70" cy="70" r="1.3" fill="#F8FAFC" />
        </g>
      </svg>
    </section>
  );
}

// 3. Vibrant Royal Indigo Word Clock (158×158)
export function WordClockWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [now, setNow] = useState(() => new Date());
  const isTr = locale?.code?.startsWith('tr') ?? true;

  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 10000);
    return () => window.clearInterval(id);
  }, []);

  const hours12 = now.getHours() % 12 || 12;
  const mins = now.getMinutes();

  const words = useMemo(() => {
    if (isTr) {
      const hourNames: Record<number, string> = {
        1: 'BİR',
        2: 'İKİ',
        3: 'ÜÇ',
        4: 'DÖRT',
        5: 'BEŞ',
        6: 'ALTI',
        7: 'YEDİ',
        8: 'SEKİZ',
        9: 'DOKUZ',
        10: 'ON',
        11: 'ON BİR',
        12: 'ON İKİ',
      };
      const period =
        now.getHours() < 6
          ? 'GECE'
          : now.getHours() < 12
            ? 'SABAH'
            : now.getHours() < 18
              ? 'ÖĞLE'
              : 'AKŞAM';
      let minPhrase = 'TAM';
      if (mins >= 5 && mins < 15) minPhrase = 'ON GEÇİYOR';
      else if (mins >= 15 && mins < 25) minPhrase = 'ÇEYREK';
      else if (mins >= 25 && mins < 35) minPhrase = 'BUÇUK';
      else if (mins >= 35 && mins < 50) minPhrase = 'VAR';
      else if (mins >= 50) minPhrase = 'AZ KALDI';
      return { top: period, mid: hourNames[hours12], bot: minPhrase };
    }

    const enHours: Record<number, string> = {
      1: 'ONE',
      2: 'TWO',
      3: 'THREE',
      4: 'FOUR',
      5: 'FIVE',
      6: 'SIX',
      7: 'SEVEN',
      8: 'EIGHT',
      9: 'NINE',
      10: 'TEN',
      11: 'ELEVEN',
      12: 'TWELVE',
    };
    const nextH = (hours12 % 12) + 1;
    let prefix = 'IT IS';
    let target = enHours[hours12];
    let suffix = "O'CLOCK";
    if (mins >= 10 && mins < 22) {
      prefix = 'QUARTER PAST';
      suffix = '';
    } else if (mins >= 22 && mins < 38) {
      prefix = 'HALF PAST';
      suffix = '';
    } else if (mins >= 38 && mins < 52) {
      prefix = 'QUARTER TO';
      target = enHours[nextH];
      suffix = '';
    }
    return { top: prefix, mid: target, bot: suffix };
  }, [hours12, mins, isTr, now]);

  const cardStyle: CSSProperties = {
    backgroundImage: 'linear-gradient(150deg, #3730A3 0%, #1E1B4B 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.16), 0 16px 34px rgba(0,0,0,0.38)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.wordClock.title')}
      style={cardStyle}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-4 text-white"
    >
      <div className="text-[11px] font-bold tracking-[0.14em] text-indigo-200/75">
        {words.top}
      </div>
      <div className="text-[28px] leading-tight font-extrabold tracking-[-0.02em] text-white">
        {words.mid}
      </div>
      <div className="flex items-center justify-between">
        <span className="text-[11px] font-bold tracking-[0.1em] text-amber-300">
          {words.bot || `${String(now.getHours()).padStart(2, '0')}:${String(mins).padStart(2, '0')}`}
        </span>
        <span className="text-[10.5px] font-medium text-indigo-200/55 tabular-nums">
          {String(now.getHours()).padStart(2, '0')}:{String(mins).padStart(2, '0')}
        </span>
      </div>
    </section>
  );
}

// 4. World Clock Widget (330×158)
const WORLD_CITY_PRESETS = [
  { name: 'Tokyo', tz: 'Asia/Tokyo' },
  { name: 'London', tz: 'Europe/London' },
  { name: 'New York', tz: 'America/New_York' },
  { name: 'Paris', tz: 'Europe/Paris' },
  { name: 'Dubai', tz: 'Asia/Dubai' },
  { name: 'Seoul', tz: 'Asia/Seoul' },
  { name: 'Berlin', tz: 'Europe/Berlin' },
  { name: 'Los Angeles', tz: 'America/Los_Angeles' },
];

export function WorldClockWidget({ locale }: { locale?: UiLocaleBundle }) {
  const [now, setNow] = useState(() => new Date());
  const [slotIndices, setSlotIndices] = useState<[number, number, number]>(() => {
    try {
      const raw = localStorage.getItem('harmonyshell_world_clock_v1');
      if (raw) {
        const arr = JSON.parse(raw);
        if (Array.isArray(arr) && arr.length === 3) return arr as [number, number, number];
      }
    } catch {
      // Ignore parse error
    }
    return [0, 1, 2];
  });

  useEffect(() => {
    const id = window.setInterval(() => setNow(new Date()), 10000);
    return () => window.clearInterval(id);
  }, []);

  const cycleCity = (slot: 0 | 1 | 2) => {
    setSlotIndices((prev) => {
      const next: [number, number, number] = [...prev] as [number, number, number];
      next[slot] = (next[slot] + 1) % WORLD_CITY_PRESETS.length;
      try {
        localStorage.setItem('harmonyshell_world_clock_v1', JSON.stringify(next));
      } catch {
        // Ignore
      }
      return next;
    });
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.worldClock.title')}
      style={MATTE_OBSIDIAN_STYLE}
      className="flex h-[158px] w-[330px] flex-col justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex items-center justify-between px-0.5 text-[11px] font-semibold text-white/60">
        <span>{tr(locale, 'widgetLib.worldClock.title')}</span>
        <span className="text-[10px] text-white/40">{tr(locale, 'widgets.worldClockTap')}</span>
      </div>

      <div className="grid flex-1 grid-cols-3 gap-2 pt-2">
        {([0, 1, 2] as const).map((slot) => {
          const city = WORLD_CITY_PRESETS[slotIndices[slot] % WORLD_CITY_PRESETS.length];
          let timeStr = '--:--';
          let hourNum = 12;
          try {
            timeStr = new Intl.DateTimeFormat('en-GB', {
              timeZone: city.tz,
              hour: '2-digit',
              minute: '2-digit',
              hour12: false,
            }).format(now);
            hourNum = Number(timeStr.split(':')[0]);
          } catch {
            // Ignore TZ fallback
          }
          const isDay = hourNum >= 6 && hourNum < 19;

          return (
            <button
              key={slot}
              type="button"
              onClick={() => cycleCity(slot)}
              className={`flex flex-col justify-between rounded-[16px] p-2.5 text-left transition-transform active:scale-[0.97] ${
                isDay
                  ? 'bg-[#1D2432] ring-1 ring-amber-400/20 hover:bg-[#232C3D]'
                  : 'bg-[#191A22] ring-1 ring-indigo-400/18 hover:bg-[#21232E]'
              }`}
            >
              <div className="flex items-center justify-between">
                {isDay ? (
                  <Sun className="h-3.5 w-3.5 text-amber-300" />
                ) : (
                  <Moon className="h-3.5 w-3.5 text-indigo-300" />
                )}
                <span className="text-[9.5px] font-medium text-white/45">
                  {isDay ? 'DAY' : 'NIGHT'}
                </span>
              </div>
              <div>
                <div className="text-[19px] leading-none font-bold text-white tabular-nums">
                  {timeStr}
                </div>
                <div className="mt-1 truncate text-[11px] font-medium text-white/75">
                  {city.name}
                </div>
              </div>
            </button>
          );
        })}
      </div>
    </section>
  );
}

// 5. Vibrant Emerald-Teal Year Progress Dot Matrix (158×158)
export function YearProgressWidget({ locale }: { locale?: UiLocaleBundle }) {
  const now = new Date();
  const year = now.getFullYear();
  const start = new Date(year, 0, 1);
  const end = new Date(year + 1, 0, 1);
  const totalDays = Math.round((end.getTime() - start.getTime()) / 86400000);
  const dayOfYear = Math.floor((now.getTime() - start.getTime()) / 86400000) + 1;
  const pct = Math.min(100, Math.round((dayOfYear / totalDays) * 100));
  const daysLeft = Math.max(0, totalDays - dayOfYear);

  const dots = 52;
  const litDots = Math.round((dayOfYear / totalDays) * dots);

  const style: CSSProperties = {
    backgroundImage: 'linear-gradient(145deg, #0D9488 0%, #064E3B 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.16), 0 16px 34px rgba(0,0,0,0.36)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.yearProgress.title')}
      style={style}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex items-baseline justify-between">
        <span className="text-[12px] font-bold tracking-[0.04em] text-teal-100/85">{year}</span>
        <span className="text-[22px] leading-none font-bold text-white tabular-nums">{pct}%</span>
      </div>

      <div
        style={{ gridTemplateColumns: 'repeat(13, minmax(0, 1fr))' }}
        className="grid gap-[3.5px] py-1"
      >
        {Array.from({ length: dots }, (_, i) => (
          <span
            key={i}
            className={`h-[5px] w-[5px] rounded-full ${
              i < litDots ? 'bg-white' : 'bg-black/28'
            }`}
          />
        ))}
      </div>

      <div className="flex items-center justify-between text-[10.5px] font-medium text-teal-100/80 tabular-nums">
        <span>
          {dayOfYear}/{totalDays}
        </span>
        <span>{tr(locale, 'widgets.daysLeft', daysLeft)}</span>
      </div>
    </section>
  );
}

// 6. Vibrant Coral Event Countdown Widget (158×158)
interface CountdownTarget {
  title: string;
  dateIso: string;
}

export function CountdownWidget({ locale }: { locale?: UiLocaleBundle }) {
  const defaultDate = useMemo(() => {
    const d = new Date();
    d.setDate(d.getDate() + 14);
    return d.toISOString().slice(0, 10);
  }, []);

  const [target, setTarget] = useState<CountdownTarget>(() => {
    try {
      const raw = localStorage.getItem('harmonyshell_countdown_v1');
      if (raw) return JSON.parse(raw) as CountdownTarget;
    } catch {
      // Ignore
    }
    return { title: tr(locale, 'widgets.countdownDefault'), dateIso: defaultDate };
  });
  const [editing, setEditing] = useState(false);

  const saveTarget = (next: CountdownTarget) => {
    setTarget(next);
    try {
      localStorage.setItem('harmonyshell_countdown_v1', JSON.stringify(next));
    } catch {
      // Ignore
    }
  };

  const todayMs = new Date().setHours(0, 0, 0, 0);
  const targetMs = new Date(`${target.dateIso}T00:00:00`).getTime();
  const daysLeft = Number.isFinite(targetMs)
    ? Math.max(0, Math.ceil((targetMs - todayMs) / 86400000))
    : 0;

  const style: CSSProperties = {
    backgroundImage: 'linear-gradient(145deg, #EA580C 0%, #BE123C 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.18), 0 16px 34px rgba(0,0,0,0.38)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.countdown.title')}
      style={style}
      className="group relative flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex items-center justify-between">
        <span className="text-[10.5px] font-bold tracking-[0.06em] text-orange-100/85 uppercase">
          {tr(locale, 'widgetLib.countdown.title')}
        </span>
        <button
          type="button"
          onClick={() => setEditing((e) => !e)}
          aria-label="Edit countdown"
          className="flex h-5 w-5 items-center justify-center rounded-full bg-black/22 text-white/85 opacity-0 transition-opacity group-hover:opacity-100 hover:bg-black/40"
        >
          <Pencil className="h-2.5 w-2.5" />
        </button>
      </div>

      {editing ? (
        <div className="flex flex-1 flex-col justify-center gap-1.5" data-no-drag="true">
          <input
            type="text"
            value={target.title}
            onChange={(e) => saveTarget({ ...target, title: e.target.value })}
            className="h-7 rounded-lg bg-black/25 px-2 text-[11.5px] font-medium text-white outline-none"
          />
          <input
            type="date"
            value={target.dateIso}
            onChange={(e) => saveTarget({ ...target, dateIso: e.target.value })}
            className="h-7 rounded-lg bg-black/25 px-2 text-[11px] text-white outline-none"
          />
          <button
            type="button"
            onClick={() => setEditing(false)}
            className="h-6 rounded-lg bg-white text-[10.5px] font-bold text-rose-700"
          >
            OK
          </button>
        </div>
      ) : (
        <>
          <div>
            <div className="text-[42px] leading-none font-extrabold tracking-[-0.04em] tabular-nums">
              {daysLeft}
            </div>
            <div className="mt-0.5 text-[11px] font-semibold text-orange-100/90">
              {tr(locale, 'widgets.daysLeft', daysLeft)}
            </div>
          </div>
          <div className="truncate text-[12px] font-semibold text-white">{target.title}</div>
        </>
      )}
    </section>
  );
}
