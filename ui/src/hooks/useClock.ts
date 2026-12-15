import { useEffect, useState } from 'react';

export interface LiveClock {
  time: string;
  dateShort: string;
  dateFull: string;
  macDateTime: string;
  dayOfMonth: number;
}

function readNow(culture: string): LiveClock {
  const now = new Date();
  const hours = String(now.getHours()).padStart(2, '0');
  const minutes = String(now.getMinutes()).padStart(2, '0');
  const day = now.getDate();
  const month = now.getMonth() + 1;

  let dateFull: string;
  let weekdayShort: string;
  let monthShort: string;
  try {
    dateFull = new Intl.DateTimeFormat(culture, {
      weekday: 'long',
      day: 'numeric',
      month: 'long',
      year: 'numeric',
    }).format(now);
    weekdayShort = new Intl.DateTimeFormat(culture, { weekday: 'short' })
      .format(now)
      .replace(/\.$/, '');
    monthShort = new Intl.DateTimeFormat(culture, { month: 'short' })
      .format(now)
      .replace(/\.$/, '');
  } catch {
    dateFull = now.toDateString();
    weekdayShort = now.toLocaleDateString('en-US', { weekday: 'short' });
    monthShort = now.toLocaleDateString('en-US', { month: 'short' });
  }

  const time = `${hours}:${minutes}`;

  return {
    time,
    dateShort: `${day}/${month}`,
    dateFull,
    macDateTime: `${weekdayShort} ${day} ${monthShort}  ${time}`,
    dayOfMonth: day,
  };
}

export function useClock(culture = 'en-US'): LiveClock {
  const [clock, setClock] = useState<LiveClock>(() => readNow(culture));

  useEffect(() => {
    setClock(readNow(culture));
    const sync = () => setClock(readNow(culture));
    const interval = window.setInterval(sync, 1000);
    return () => window.clearInterval(interval);
  }, [culture]);

  return clock;
}
