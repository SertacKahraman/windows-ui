import { useEffect, useState, type CSSProperties } from 'react';
import type { UiLocaleBundle } from '../../../bridge/types';
import { tr } from '../../../i18n/i18n';

export interface DailyForecastItem {
  dateIso: string;
  code: number;
  highC: number;
  lowC: number;
}

export interface AutoWeatherData {
  city: string;
  tempC: number;
  highC: number;
  lowC: number;
  humidity: number;
  windKmh: number;
  code: number;
  isDay: boolean;
  sunriseIso?: string;
  sunsetIso?: string;
  daily: DailyForecastItem[];
  fetchedAtMs: number;
}

const STORAGE_KEY = 'harmonyshell_weather_v3';
const REFRESH_MS = 30 * 60 * 1000;

export const DEFAULT_AUTO_WEATHER: AutoWeatherData = {
  city: '—',
  tempC: 18,
  highC: 21,
  lowC: 13,
  humidity: 58,
  windKmh: 11,
  code: 1,
  isDay: true,
  daily: [],
  fetchedAtMs: 0,
};

let currentWeather: AutoWeatherData = (() => {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (raw) {
      return { ...DEFAULT_AUTO_WEATHER, ...(JSON.parse(raw) as Partial<AutoWeatherData>) };
    }
  } catch {
    // Ignore storage error
  }
  return DEFAULT_AUTO_WEATHER;
})();

const subscribers = new Set<(data: AutoWeatherData) => void>();
let inFlightFetch: Promise<void> | null = null;
let sharedIntervalId: number | null = null;

function publishWeather(next: AutoWeatherData) {
  currentWeather = next;
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(next));
  } catch {
    // Ignore storage error
  }
  for (const listener of subscribers) {
    listener(currentWeather);
  }
}

async function detectAutoGeoLocation(): Promise<{
  city: string;
  lat: number;
  lon: number;
} | null> {
  try {
    const res = await fetch('https://get.geojs.io/v1/ip/geo.json');
    if (res.ok) {
      const geo = (await res.json()) as {
        city?: string;
        latitude?: string;
        longitude?: string;
      };
      const lat = Number(geo.latitude);
      const lon = Number(geo.longitude);
      if (Number.isFinite(lat) && Number.isFinite(lon)) {
        return { city: geo.city || '—', lat, lon };
      }
    }
  } catch {
    // Fall through to secondary automatic provider
  }

  try {
    const res = await fetch('https://ipwho.is/');
    if (res.ok) {
      const geo = (await res.json()) as {
        success?: boolean;
        city?: string;
        latitude?: number;
        longitude?: number;
      };
      if (
        geo.success !== false &&
        typeof geo.latitude === 'number' &&
        typeof geo.longitude === 'number'
      ) {
        return { city: geo.city || '—', lat: geo.latitude, lon: geo.longitude };
      }
    }
  } catch {
    // Offline
  }

  return null;
}

async function ensureFreshWeather(force = false): Promise<void> {
  if (!force && currentWeather.fetchedAtMs > 0 && Date.now() - currentWeather.fetchedAtMs < 5 * 60 * 1000) {
    return;
  }
  if (inFlightFetch) return inFlightFetch;

  inFlightFetch = (async () => {
    try {
      const geo = await detectAutoGeoLocation();
      if (!geo) return;

      const url = `https://api.open-meteo.com/v1/forecast?latitude=${geo.lat}&longitude=${geo.lon}&current=temperature_2m,relative_humidity_2m,weather_code,wind_speed_10m,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset&forecast_days=5&timezone=auto`;
      const wRes = await fetch(url);
      if (!wRes.ok) return;
      const data = (await wRes.json()) as {
        current?: {
          temperature_2m?: number;
          relative_humidity_2m?: number;
          weather_code?: number;
          wind_speed_10m?: number;
          is_day?: number;
        };
        daily?: {
          time?: string[];
          weather_code?: number[];
          temperature_2m_max?: number[];
          temperature_2m_min?: number[];
          sunrise?: string[];
          sunset?: string[];
        };
      };

      if (!data.current) return;
      const times = data.daily?.time ?? [];
      const daily: DailyForecastItem[] = times.slice(0, 5).map((dateIso, i) => ({
        dateIso,
        code: data.daily?.weather_code?.[i] ?? 1,
        highC: data.daily?.temperature_2m_max?.[i] ?? 20,
        lowC: data.daily?.temperature_2m_min?.[i] ?? 12,
      }));

      publishWeather({
        city: geo.city,
        tempC: data.current.temperature_2m ?? 18,
        highC: daily[0]?.highC ?? 21,
        lowC: daily[0]?.lowC ?? 13,
        humidity: Math.round(data.current.relative_humidity_2m ?? 58),
        windKmh: Math.round(data.current.wind_speed_10m ?? 10),
        code: data.current.weather_code ?? 1,
        isDay: (data.current.is_day ?? 1) === 1,
        sunriseIso: data.daily?.sunrise?.[0],
        sunsetIso: data.daily?.sunset?.[0],
        daily,
        fetchedAtMs: Date.now(),
      });
    } catch {
      // Keep cached weather on offline errors
    } finally {
      inFlightFetch = null;
    }
  })();

  return inFlightFetch;
}

export function useAutoWeather(): AutoWeatherData {
  const [weather, setWeather] = useState<AutoWeatherData>(currentWeather);

  useEffect(() => {
    subscribers.add(setWeather);
    void ensureFreshWeather();
    if (sharedIntervalId === null) {
      sharedIntervalId = window.setInterval(() => void ensureFreshWeather(true), REFRESH_MS);
    }
    return () => {
      subscribers.delete(setWeather);
      if (subscribers.size === 0 && sharedIntervalId !== null) {
        window.clearInterval(sharedIntervalId);
        sharedIntervalId = null;
      }
    };
  }, []);

  return weather;
}

export function toUnitTemp(celsius: number, unit: 'c' | 'f'): number {
  return unit === 'f' ? Math.round((celsius * 9) / 5 + 32) : Math.round(celsius);
}

export function describeWeatherCode(code: number, locale?: UiLocaleBundle): string {
  if (code === 0) return tr(locale, 'widgets.weatherClear');
  if (code <= 2) return tr(locale, 'widgets.weatherPartlyCloudy');
  if (code === 3) return tr(locale, 'widgets.weatherCloudy');
  if (code === 45 || code === 48) return tr(locale, 'widgets.weatherFog');
  if (code >= 51 && code <= 67) return tr(locale, 'widgets.weatherRain');
  if (code >= 71 && code <= 77) return tr(locale, 'widgets.weatherSnow');
  if (code >= 80 && code <= 82) return tr(locale, 'widgets.weatherShowers');
  if (code >= 95) return tr(locale, 'widgets.weatherStorm');
  return tr(locale, 'widgets.weatherPartlyCloudy');
}

export function resolveMatteWeatherSurface(code: number, isDay: boolean): CSSProperties {
  if (!isDay) {
    return {
      backgroundImage: 'linear-gradient(180deg, #0D1426 0%, #16223E 58%, #1E2E52 100%)',
      boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.12), 0 16px 34px rgba(0,0,0,0.4)',
    };
  }
  if ((code >= 51 && code <= 67) || code >= 80) {
    return {
      backgroundImage: 'linear-gradient(180deg, #2A3C52 0%, #3A506B 58%, #4B6584 100%)',
      boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.14), 0 16px 34px rgba(0,0,0,0.34)',
    };
  }
  if (code === 3 || code === 45 || code === 48) {
    return {
      backgroundImage: 'linear-gradient(180deg, #435D78 0%, #567391 60%, #6D8AA8 100%)',
      boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.16), 0 16px 34px rgba(0,0,0,0.3)',
    };
  }
  return {
    backgroundImage: 'linear-gradient(180deg, #1761B8 0%, #277BD4 58%, #4A9DE5 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.18), 0 16px 34px rgba(0,0,0,0.3)',
  };
}
