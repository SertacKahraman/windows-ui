import { useId, useMemo, useState, type CSSProperties } from 'react';
import { ChevronLeft, ChevronRight, Droplets, Navigation, Sunrise, Sunset, Wind } from 'lucide-react';
import type { UiLocaleBundle } from '../../../bridge/types';
import { getLocaleCulture, tr } from '../../../i18n/i18n';
import {
  describeWeatherCode,
  resolveMatteWeatherSurface,
  toUnitTemp,
  useAutoWeather,
} from './weatherStore';
import { MATTE_PAPER_STYLE } from './widgetRegistry';

function IllustratedWeatherIcon({
  code,
  isDay,
  className = 'h-[26px] w-[30px]',
}: {
  code: number;
  isDay: boolean;
  className?: string;
}) {
  const uid = useId().replace(/:/g, '');
  const isClear = code === 0;
  const isPartly = code === 1 || code === 2;
  const isRain = (code >= 51 && code <= 67) || (code >= 80 && code <= 82);
  const isSnow = code >= 71 && code <= 77;
  const isStorm = code >= 95;
  const isFog = code === 45 || code === 48;

  return (
    <svg viewBox="0 0 36 32" className={className} aria-hidden="true">
      <defs>
        <linearGradient id={`sun-${uid}`} x1="0%" y1="0%" x2="100%" y2="100%">
          <stop offset="0%" stopColor="#FFE97D" />
          <stop offset="100%" stopColor="#FF9F0A" />
        </linearGradient>
        <linearGradient id={`moon-${uid}`} x1="0%" y1="0%" x2="100%" y2="100%">
          <stop offset="0%" stopColor="#F8FAFC" />
          <stop offset="100%" stopColor="#CBD5E1" />
        </linearGradient>
        <linearGradient id={`cloud-${uid}`} x1="0%" y1="0%" x2="0%" y2="100%">
          <stop offset="0%" stopColor="#FFFFFF" />
          <stop offset="100%" stopColor="#D7E3F1" />
        </linearGradient>
        <linearGradient id={`darkcloud-${uid}`} x1="0%" y1="0%" x2="0%" y2="100%">
          <stop offset="0%" stopColor="#E2E8F0" />
          <stop offset="100%" stopColor="#94A3B8" />
        </linearGradient>
      </defs>

      {isClear && isDay && (
        <g>
          <circle cx="18" cy="16" r="10.5" fill="#FFD60A" opacity="0.24" />
          <circle cx="18" cy="16" r="7.5" fill={`url(#sun-${uid})`} />
        </g>
      )}

      {isClear && !isDay && (
        <g>
          <path
            d="M21.5 6.5a9.5 9.5 0 1 0 7.2 15.6A8.2 8.2 0 0 1 21.5 6.5Z"
            fill={`url(#moon-${uid})`}
          />
          <circle cx="26.5" cy="9.5" r="1.2" fill="#FDE68A" />
        </g>
      )}

      {isPartly && (
        <g>
          {isDay ? (
            <circle cx="23.5" cy="11" r="6" fill={`url(#sun-${uid})`} />
          ) : (
            <path
              d="M24 5.8a6 6 0 1 0 4.6 9.8A5.2 5.2 0 0 1 24 5.8Z"
              fill={`url(#moon-${uid})`}
            />
          )}
          <path
            d="M11 25h14.5a5 5 0 0 0 .5-10A7.2 7.2 0 0 0 11.8 13.5 5.6 5.6 0 0 0 11 25Z"
            fill={`url(#cloud-${uid})`}
          />
        </g>
      )}

      {!isClear && !isPartly && !isFog && (
        <g>
          <path
            d="M9.5 21h16.5a5 5 0 0 0 .5-10A7.4 7.4 0 0 0 12 9.5 5.6 5.6 0 0 0 9.5 21Z"
            fill={isStorm || isRain ? `url(#darkcloud-${uid})` : `url(#cloud-${uid})`}
          />
          {isRain && (
            <g stroke="#7DD3FC" strokeWidth="1.9" strokeLinecap="round">
              <line x1="12.5" y1="23.5" x2="11" y2="27.5" />
              <line x1="18" y1="23.5" x2="16.5" y2="28" />
              <line x1="23.5" y1="23.5" x2="22" y2="27.5" />
            </g>
          )}
          {isSnow && (
            <g fill="#FFFFFF">
              <circle cx="12.5" cy="25.5" r="1.5" />
              <circle cx="18" cy="26.8" r="1.5" />
              <circle cx="23.5" cy="25.5" r="1.5" />
            </g>
          )}
          {isStorm && (
            <path d="M19 21.5l-3.8 5.2h3.1l-1.5 4.3 5.2-6h-3.2z" fill="#FCD34D" />
          )}
        </g>
      )}

      {isFog && (
        <g stroke="#E2E8F0" strokeWidth="2.1" strokeLinecap="round">
          <line x1="7" y1="12" x2="27" y2="12" opacity="0.9" />
          <line x1="10" y1="17" x2="30" y2="17" opacity="0.75" />
          <line x1="6" y1="22" x2="25" y2="22" opacity="0.58" />
        </g>
      )}
    </svg>
  );
}

// 7. Physical Tear-Off Desk Calendar (158×158)
export function CalendarWidget({ locale }: { locale?: UiLocaleBundle }) {
  const now = new Date();
  const [monthOffset, setMonthOffset] = useState(0);
  const viewDate = useMemo(
    () => new Date(now.getFullYear(), now.getMonth() + monthOffset, 1),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [now.getFullYear(), now.getMonth(), monthOffset]
  );

  const year = viewDate.getFullYear();
  const month = viewDate.getMonth();
  const isCurrentMonth = year === now.getFullYear() && month === now.getMonth();
  const today = now.getDate();
  const culture = getLocaleCulture(locale);

  const monthTitle = useMemo(() => {
    try {
      const label = new Intl.DateTimeFormat(culture, { month: 'long' }).format(viewDate);
      return (isCurrentMonth ? label : `${label} ${year}`).toLocaleUpperCase(culture);
    } catch {
      return new Intl.DateTimeFormat('en-US', { month: 'long' })
        .format(viewDate)
        .toUpperCase();
    }
  }, [viewDate, year, isCurrentMonth, culture]);

  const cells = useMemo(() => {
    const first = new Date(year, month, 1);
    const offset = (first.getDay() + 6) % 7;
    const daysInMonth = new Date(year, month + 1, 0).getDate();
    const list: (number | null)[] = Array(offset).fill(null);
    for (let d = 1; d <= daysInMonth; d++) list.push(d);
    return list;
  }, [year, month]);

  const weekdays = useMemo(() => {
    const monday = new Date(2024, 0, 1);
    return Array.from({ length: 7 }, (_, i) => {
      const d = new Date(monday.getFullYear(), monday.getMonth(), monday.getDate() + i);
      try {
        return new Intl.DateTimeFormat(culture, { weekday: 'narrow' }).format(d);
      } catch {
        return new Intl.DateTimeFormat('en-US', { weekday: 'narrow' }).format(d);
      }
    });
  }, [culture]);

  return (
    <section
      aria-label={tr(locale, 'widgets.calendarAria')}
      style={MATTE_PAPER_STYLE}
      className="group flex h-[158px] w-[158px] flex-col overflow-hidden rounded-[26px] text-slate-900"
    >
      <div className="flex items-center justify-between gap-1 bg-[#FF3B30] px-3.5 py-2 text-white shadow-[inset_0_-1px_0_rgba(0,0,0,0.1)]">
        <button
          type="button"
          onClick={() => setMonthOffset(0)}
          className="truncate text-left text-[10.5px] font-bold tracking-[0.06em] text-white transition-opacity hover:opacity-85"
        >
          {monthTitle}
        </button>
        <div className="flex items-center gap-0.5 opacity-0 transition-opacity duration-150 group-hover:opacity-100">
          <button
            type="button"
            onClick={() => setMonthOffset((m) => m - 1)}
            aria-label={tr(locale, 'widgets.prevMonth')}
            className="flex h-4 w-4 items-center justify-center rounded-full text-white/85 hover:bg-black/18"
          >
            <ChevronLeft className="h-3 w-3" />
          </button>
          <button
            type="button"
            onClick={() => setMonthOffset((m) => m + 1)}
            aria-label={tr(locale, 'widgets.nextMonth')}
            className="flex h-4 w-4 items-center justify-center rounded-full text-white/85 hover:bg-black/18"
          >
            <ChevronRight className="h-3 w-3" />
          </button>
        </div>
      </div>

      <div className="grid flex-1 grid-cols-7 items-center px-3 pt-1.5 pb-2.5 text-center">
        {weekdays.map((wd, idx) => (
          <span
            key={idx}
            className={`text-[8.5px] font-bold ${idx >= 5 ? 'text-slate-400' : 'text-slate-500'}`}
          >
            {wd}
          </span>
        ))}
        {cells.map((day, idx) => {
          const isToday = isCurrentMonth && day === today;
          const isWeekend = idx % 7 >= 5;
          return (
            <span
              key={idx}
              className={`mx-auto flex h-[17px] w-[17px] items-center justify-center rounded-full text-[9.5px] font-semibold tabular-nums ${
                isToday
                  ? 'bg-[#FF3B30] text-white shadow-[0_2px_6px_rgba(255,59,48,0.4)]'
                  : day == null
                    ? ''
                    : isWeekend
                      ? 'text-slate-400'
                      : 'text-slate-800 hover:bg-slate-200/75'
              }`}
            >
              {day ?? ''}
            </span>
          );
        })}
      </div>
    </section>
  );
}

// 8. Bold Apple Crimson Today Date Card (158×158)
export function TodayDateWidget({ locale }: { locale?: UiLocaleBundle }) {
  const now = new Date();
  const culture = getLocaleCulture(locale);
  const weekday = useMemo(() => {
    try {
      return new Intl.DateTimeFormat(culture, { weekday: 'long' }).format(now);
    } catch {
      return '';
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [now.getDate(), culture]);

  const monthStr = useMemo(() => {
    try {
      return new Intl.DateTimeFormat(culture, { month: 'short', year: 'numeric' }).format(now);
    } catch {
      return '';
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [now.getMonth(), culture]);

  const style: CSSProperties = {
    backgroundImage: 'linear-gradient(150deg, #FF3B30 0%, #E11D48 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.22), 0 16px 34px rgba(0,0,0,0.34)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.todayDate.title')}
      style={style}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-4 text-white"
    >
      <div className="text-[12px] font-bold tracking-[0.04em] text-rose-100 uppercase capitalize">
        {weekday}
      </div>
      <div className="text-[62px] leading-none font-extrabold tracking-[-0.04em] tabular-nums">
        {now.getDate()}
      </div>
      <div className="text-[11.5px] font-semibold text-rose-100/90 capitalize">{monthStr}</div>
    </section>
  );
}

function WeatherAmbientParticles({ code, isDay }: { code: number; isDay: boolean }) {
  const isRain = (code >= 51 && code <= 67) || (code >= 80 && code <= 82) || code >= 95;
  const isSnow = code >= 71 && code <= 77;
  const isClearNight = !isDay && code <= 2;
  const isClearDay = isDay && code <= 1;

  if (isRain) {
    const drops = ['16%', '29%', '43%', '57%', '70%', '84%'];
    return (
      <div className="pointer-events-none absolute inset-0 overflow-hidden" aria-hidden="true">
        {drops.map((left, idx) => (
          <span
            key={idx}
            style={
              {
                '--dur': `${0.95 + (idx % 3) * 0.12}s`,
                '--delay': `${idx * 0.18}s`,
                left,
              } as CSSProperties
            }
            className="hw-rain-drop absolute top-0 h-4 w-[1.5px] rounded-full bg-white/55"
          />
        ))}
      </div>
    );
  }
  if (isSnow) {
    const flakes = ['15%', '34%', '52%', '71%', '86%'];
    return (
      <div className="pointer-events-none absolute inset-0 overflow-hidden" aria-hidden="true">
        {flakes.map((left, idx) => (
          <span
            key={idx}
            style={
              {
                '--dur': `${2.9 + (idx % 3) * 0.4}s`,
                '--delay': `${idx * 0.35}s`,
                left,
              } as CSSProperties
            }
            className="hw-snow-flake absolute top-0 h-1.5 w-1.5 rounded-full bg-white/80"
          />
        ))}
      </div>
    );
  }
  if (isClearNight) {
    const stars = [
      { top: '16px', right: '26px' },
      { top: '34px', right: '14px' },
      { top: '26px', right: '48px' },
      { top: '52px', right: '32px' },
    ];
    return (
      <div className="pointer-events-none absolute inset-0 overflow-hidden" aria-hidden="true">
        {stars.map((s, idx) => (
          <span
            key={idx}
            style={
              {
                '--dur': `${2.5 + idx * 0.3}s`,
                '--delay': `${idx * 0.4}s`,
                top: s.top,
                right: s.right,
              } as CSSProperties
            }
            className="hw-star-dot absolute h-[3px] w-[3px] rounded-full bg-white"
          />
        ))}
      </div>
    );
  }
  if (isClearDay) {
    return (
      <div
        aria-hidden="true"
        className="hw-sun-halo pointer-events-none absolute -top-6 -right-6 h-20 w-20 rounded-full bg-[#FFE17D]/28"
      />
    );
  }
  return null;
}

// 9. Animated Auto-Location Weather Widget (158×158)
export function WeatherWidget({
  unit,
  locale,
}: {
  unit: 'c' | 'f';
  locale?: UiLocaleBundle;
}) {
  const weather = useAutoWeather();
  const displayTemp = toUnitTemp(weather.tempC, unit);
  const displayHigh = toUnitTemp(weather.highC, unit);
  const displayLow = toUnitTemp(weather.lowC, unit);

  return (
    <section
      aria-label={tr(locale, 'widgets.weatherAria')}
      style={resolveMatteWeatherSurface(weather.code, weather.isDay)}
      className="relative flex h-[158px] w-[158px] flex-col justify-between overflow-hidden rounded-[26px] p-3.5 text-white"
    >
      <WeatherAmbientParticles code={weather.code} isDay={weather.isDay} />

      <div className="relative z-10">
        <div className="flex items-center gap-1">
          <span className="truncate text-[13px] font-semibold tracking-[-0.01em]">
            {weather.city}
          </span>
          <Navigation className="h-2.5 w-2.5 shrink-0 fill-white/90 text-white/90" aria-hidden="true" />
        </div>
        <div className="mt-0.5 text-[42px] leading-none font-light tracking-[-0.04em] tabular-nums">
          {displayTemp}°
        </div>
      </div>

      <div className="relative z-10 space-y-1">
        <IllustratedWeatherIcon code={weather.code} isDay={weather.isDay} />
        <div className="truncate text-[11.5px] font-medium text-white/95">
          {describeWeatherCode(weather.code, locale)}
        </div>
        <div className="space-y-1">
          <div className="text-[10.5px] font-medium text-white/85 tabular-nums">
            {tr(locale, 'widgets.weatherHighLow', displayHigh, displayLow)}
          </div>
          <div aria-hidden="true" className="h-[3.5px] w-full overflow-hidden rounded-full bg-black/22">
            <div className="h-full w-full rounded-full bg-gradient-to-r from-sky-200 via-amber-200 to-orange-300" />
          </div>
        </div>
      </div>
    </section>
  );
}

// 10. 5-Day Auto-Location Weather Forecast Widget (330×158)
export function WeatherForecastWidget({
  unit,
  locale,
}: {
  unit: 'c' | 'f';
  locale?: UiLocaleBundle;
}) {
  const weather = useAutoWeather();
  const culture = getLocaleCulture(locale);
  const displayTemp = toUnitTemp(weather.tempC, unit);

  const days = useMemo(() => {
    if (weather.daily.length > 0) return weather.daily.slice(0, 5);
    return Array.from({ length: 5 }, (_, i) => {
      const d = new Date();
      d.setDate(d.getDate() + i);
      return {
        dateIso: d.toISOString().slice(0, 10),
        code: weather.code,
        highC: weather.highC,
        lowC: weather.lowC,
      };
    });
  }, [weather]);

  return (
    <section
      aria-label={tr(locale, 'widgetLib.weatherForecast.title')}
      style={resolveMatteWeatherSurface(weather.code, weather.isDay)}
      className="relative flex h-[158px] w-[330px] flex-col justify-between overflow-hidden rounded-[26px] p-4 text-white"
    >
      <WeatherAmbientParticles code={weather.code} isDay={weather.isDay} />

      <div className="relative z-10 flex items-center justify-between gap-2">
        <div className="min-w-0">
          <div className="flex items-center gap-1">
            <span className="truncate text-[13px] font-semibold">{weather.city}</span>
            <Navigation className="h-2.5 w-2.5 shrink-0 fill-white/90 text-white/90" aria-hidden="true" />
          </div>
          <div className="text-[11px] font-medium text-white/80">
            {describeWeatherCode(weather.code, locale)}
          </div>
        </div>

        <div className="flex items-center gap-3">
          <div className="flex flex-col items-end text-[10px] font-medium text-white/78">
            <span className="flex items-center gap-1">
              <Droplets className="h-3 w-3" /> {weather.humidity}%
            </span>
            <span className="flex items-center gap-1">
              <Wind className="h-3 w-3" /> {weather.windKmh} km/h
            </span>
          </div>
          <div className="text-[36px] leading-none font-light tracking-[-0.04em] tabular-nums">
            {displayTemp}°
          </div>
        </div>
      </div>

      <div className="relative z-10 grid grid-cols-5 gap-1.5 pt-2">
        {days.map((d, idx) => {
          let label = '';
          try {
            label = new Intl.DateTimeFormat(culture, { weekday: 'short' }).format(
              new Date(`${d.dateIso}T12:00:00`)
            );
          } catch {
            label = d.dateIso.slice(8);
          }
          return (
            <div
              key={idx}
              className="flex flex-col items-center justify-between rounded-[14px] bg-black/18 py-1.5"
            >
              <span className="text-[9.5px] font-semibold text-white/80 capitalize">{label}</span>
              <IllustratedWeatherIcon
                code={d.code}
                isDay={true}
                className="my-0.5 h-[20px] w-[22px]"
              />
              <span className="text-[10.5px] font-bold text-white tabular-nums">
                {toUnitTemp(d.highC, unit)}°
              </span>
            </div>
          );
        })}
      </div>
    </section>
  );
}

// 11. Sunrise / Sunset & Moon Phase Widget (158×158)
export function SunMoonWidget({ locale }: { locale?: UiLocaleBundle }) {
  const weather = useAutoWeather();
  const sunriseDate = weather.sunriseIso ? new Date(weather.sunriseIso) : null;
  const sunsetDate = weather.sunsetIso ? new Date(weather.sunsetIso) : null;

  const fmtTime = (d: Date | null, fallback: string) =>
    d && Number.isFinite(d.getTime())
      ? `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`
      : fallback;

  const nowMs = Date.now();
  const progress =
    sunriseDate && sunsetDate && sunsetDate.getTime() > sunriseDate.getTime()
      ? Math.max(
          0,
          Math.min(
            1,
            (nowMs - sunriseDate.getTime()) / (sunsetDate.getTime() - sunriseDate.getTime())
          )
        )
      : weather.isDay
        ? 0.52
        : 0;

  // Approximate lunar illumination %
  const synodic = 29.53058867;
  const knownNewMoon = Date.UTC(2000, 0, 6, 18, 14, 0);
  const phase = (((nowMs - knownNewMoon) / 86400000) % synodic + synodic) % synodic / synodic;
  const illumPct = Math.round(((1 - Math.cos(phase * 2 * Math.PI)) / 2) * 100);

  const angle = Math.PI * (1 - progress);
  const dotX = 65 + 48 * Math.cos(angle);
  const dotY = 58 - 44 * Math.sin(angle);

  const style: CSSProperties = {
    backgroundImage: 'linear-gradient(160deg, #1E1B4B 0%, #581C87 48%, #9A3412 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.16), 0 16px 34px rgba(0,0,0,0.4)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.sunMoon.title')}
      style={style}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex items-center justify-between text-[10.5px] font-semibold text-amber-100/85">
        <span className="truncate">{weather.city}</span>
        <span className="tabular-nums">☾ {illumPct}%</span>
      </div>

      <svg viewBox="0 0 130 66" className="h-[68px] w-full" aria-hidden="true">
        <line x1="8" y1="58" x2="122" y2="58" stroke="rgba(255,255,255,0.2)" strokeWidth="1" />
        <path
          d="M 17 58 A 48 44 0 0 1 113 58"
          fill="none"
          stroke="rgba(255,255,255,0.22)"
          strokeDasharray="3 3"
          strokeWidth="1.6"
        />
        {weather.isDay && (
          <circle
            cx={dotX}
            cy={dotY}
            r="6"
            fill="#FCD34D"
            stroke="rgba(255,255,255,0.85)"
            strokeWidth="1.5"
          />
        )}
      </svg>

      <div className="flex items-center justify-between text-[10.5px] font-semibold tabular-nums">
        <span className="flex items-center gap-1 text-amber-200">
          <Sunrise className="h-3.5 w-3.5" /> {fmtTime(sunriseDate, '06:42')}
        </span>
        <span className="flex items-center gap-1 text-orange-200">
          <Sunset className="h-3.5 w-3.5" /> {fmtTime(sunsetDate, '17:58')}
        </span>
      </div>
    </section>
  );
}
