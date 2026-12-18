import { useEffect, useId, useMemo, useState, type CSSProperties } from 'react';
import {
  ArrowDown,
  ArrowUp,
  BatteryCharging,
  Camera,
  HardDrive,
  Lock,
  Settings,
  Volume2,
  VolumeX,
  Wifi,
  WifiOff,
  Zap,
} from 'lucide-react';
import { sertachUIBridge } from '../../../bridge/sertachUIBridge';
import type { SystemStatus, UiLocaleBundle } from '../../../bridge/types';
import { tr } from '../../../i18n/i18n';
import { MATTE_OBSIDIAN_STYLE, MATTE_PAPER_STYLE } from './widgetRegistry';

// 12. System Monitor Sparkline Area Graphs (330×158)
function SparklineBay({
  title,
  value,
  samples,
  stroke,
  fillTop,
}: {
  title: string;
  value: number;
  samples: number[];
  stroke: string;
  fillTop: string;
}) {
  const gradId = useId().replace(/:/g, '');
  const w = 132;
  const h = 50;
  const padTop = 5;
  const padBottom = 3;
  const usableH = h - padTop - padBottom;

  const pts = useMemo(() => {
    const list = samples.length >= 2 ? samples : [value, value];
    return list.map((v, idx) => {
      const x = (idx / (list.length - 1)) * w;
      const clamped = Math.max(0, Math.min(100, v));
      const y = padTop + usableH * (1 - clamped / 100);
      return { x, y };
    });
  }, [samples, value, usableH]);

  const linePath = useMemo(() => {
    if (pts.length === 0) return '';
    return pts.map((p, idx) => `${idx === 0 ? 'M' : 'L'}${p.x.toFixed(1)},${p.y.toFixed(1)}`).join(' ');
  }, [pts]);

  const areaPath = useMemo(() => {
    if (pts.length === 0) return '';
    const last = pts[pts.length - 1];
    const first = pts[0];
    return `${linePath} L${last.x.toFixed(1)},${h} L${first.x.toFixed(1)},${h} Z`;
  }, [linePath, pts]);

  return (
    <div className="flex flex-1 flex-col justify-between overflow-hidden rounded-[14px] bg-[#1A1C22] p-2.5 ring-1 ring-white/6">
      <div className="flex items-baseline justify-between">
        <span className="text-[10.5px] font-semibold tracking-[0.04em] text-white/55">{title}</span>
        <span className="text-[18px] leading-none font-bold text-white tabular-nums">
          {Math.max(0, Math.min(100, value))}%
        </span>
      </div>

      <svg
        viewBox={`0 0 ${w} ${h}`}
        preserveAspectRatio="none"
        className="mt-1.5 h-[50px] w-full overflow-visible"
        aria-hidden="true"
      >
        <defs>
          <linearGradient id={`sg-${gradId}`} x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor={fillTop} stopOpacity="0.34" />
            <stop offset="100%" stopColor={fillTop} stopOpacity="0.02" />
          </linearGradient>
        </defs>
        <line
          x1="0"
          y1={h * 0.35}
          x2={w}
          y2={h * 0.35}
          stroke="rgba(255,255,255,0.06)"
          strokeDasharray="2 3"
          strokeWidth="0.8"
        />
        <line
          x1="0"
          y1={h * 0.7}
          x2={w}
          y2={h * 0.7}
          stroke="rgba(255,255,255,0.06)"
          strokeDasharray="2 3"
          strokeWidth="0.8"
        />
        <path d={areaPath} fill={`url(#sg-${gradId})`} />
        <path
          d={linePath}
          fill="none"
          stroke={stroke}
          strokeWidth="1.9"
          strokeLinecap="round"
          strokeLinejoin="round"
        />
      </svg>
    </div>
  );
}

export function SystemGraphsWidget({
  system,
  locale,
}: {
  system: SystemStatus;
  locale?: UiLocaleBundle;
}) {
  const HISTORY_LEN = 22;
  const [cpuHist, setCpuHist] = useState<number[]>(() =>
    Array.from({ length: HISTORY_LEN }, () => system.cpuPercent)
  );
  const [ramHist, setRamHist] = useState<number[]>(() =>
    Array.from({ length: HISTORY_LEN }, () => system.ramPercent)
  );

  useEffect(() => {
    setCpuHist((prev) => [...prev.slice(-(HISTORY_LEN - 1)), system.cpuPercent]);
    setRamHist((prev) => [...prev.slice(-(HISTORY_LEN - 1)), system.ramPercent]);
  }, [system.cpuPercent, system.ramPercent]);

  const cpuStroke =
    system.cpuPercent >= 90 ? '#FF453A' : system.cpuPercent >= 75 ? '#FF9F0A' : '#F8FAFC';
  const powerPct = system.hasBattery ? system.batteryPercent : system.muted ? 0 : system.volume;
  const powerColor = system.hasBattery
    ? !system.batteryCharging && system.batteryPercent <= 15
      ? '#FF453A'
      : !system.batteryCharging && system.batteryPercent <= 25
        ? '#FF9F0A'
        : '#30D158'
    : system.muted
      ? '#64748B'
      : '#30D158';

  return (
    <section
      aria-label={tr(locale, 'widgetLib.systemGraphs.title')}
      style={MATTE_OBSIDIAN_STYLE}
      className="flex h-[158px] w-[330px] flex-col justify-between rounded-[26px] p-3 text-white"
    >
      <div className="flex flex-1 gap-2.5">
        <SparklineBay
          title="CPU"
          value={system.cpuPercent}
          samples={cpuHist}
          stroke={cpuStroke}
          fillTop={cpuStroke}
        />
        <SparklineBay
          title="RAM"
          value={system.ramPercent}
          samples={ramHist}
          stroke="#CBD5E1"
          fillTop="#CBD5E1"
        />
      </div>

      <div className="mt-2.5 flex items-center justify-between gap-2.5 rounded-[12px] bg-[#1A1C22] px-3 py-1.5 ring-1 ring-white/6">
        <div className="flex items-center gap-2">
          {system.hasBattery ? (
            system.batteryCharging ? (
              <BatteryCharging className="h-3.5 w-3.5 text-[#30D158]" aria-hidden="true" />
            ) : (
              <span className="flex h-3 w-5 items-center rounded-[3px] border border-white/45 p-[1.5px]">
                <span
                  className="h-full rounded-[1.5px] transition-all duration-300"
                  style={{
                    width: `${Math.max(8, Math.min(100, powerPct))}%`,
                    backgroundColor: powerColor,
                  }}
                />
              </span>
            )
          ) : (
            <Volume2 className="h-3.5 w-3.5 text-white/75" aria-hidden="true" />
          )}

          <span className="text-[11px] font-semibold text-white/90 tabular-nums">{powerPct}%</span>
          <span className="text-[10.5px] text-white/45">
            {system.hasBattery ? tr(locale, 'system.battery') : tr(locale, 'system.volume')}
          </span>
        </div>

        <div className="flex min-w-0 items-center gap-1.5 text-[11px] font-medium text-white/78">
          {system.wifiConnected ? (
            <Wifi className="h-3.5 w-3.5 shrink-0 text-[#30D158]" aria-hidden="true" />
          ) : (
            <WifiOff className="h-3.5 w-3.5 shrink-0 text-white/40" aria-hidden="true" />
          )}
          <span className="max-w-[115px] truncate">
            {system.wifiConnected ? system.wifiSsid : tr(locale, 'system.offline')}
          </span>
          {system.wifiConnected && typeof system.wifiSignalPercent === 'number' && (
            <span className="shrink-0 text-[10px] text-white/45 tabular-nums">
              {system.wifiSignalPercent}%
            </span>
          )}
        </div>
      </div>
    </section>
  );
}

// 13. Vibrant Apple Green Battery Power Gauge (158×158)
export function BatteryPowerWidget({
  system,
  locale,
}: {
  system: SystemStatus;
  locale?: UiLocaleBundle;
}) {
  const pct = system.hasBattery ? system.batteryPercent : system.muted ? 0 : system.volume;
  const isLow = system.hasBattery && !system.batteryCharging && pct <= 20;
  const r = 34;
  const circ = 2 * Math.PI * r;
  const offset = circ * (1 - Math.max(0, Math.min(100, pct)) / 100);

  const style: CSSProperties = {
    backgroundImage: isLow
      ? 'linear-gradient(150deg, #DC2626 0%, #7F1D1D 100%)'
      : 'linear-gradient(150deg, #16A34A 0%, #14532D 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(255,255,255,0.18), 0 16px 34px rgba(0,0,0,0.36)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.batteryPower.title')}
      style={style}
      className="flex h-[158px] w-[158px] flex-col items-center justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex w-full items-center justify-between text-[11px] font-semibold text-white/85">
        <span>{system.hasBattery ? tr(locale, 'system.battery') : tr(locale, 'system.volume')}</span>
        {system.hasBattery && system.batteryCharging && (
          <Zap className="h-3.5 w-3.5 fill-amber-300 text-amber-300" aria-hidden="true" />
        )}
      </div>

      <div className="relative flex h-[84px] w-[84px] items-center justify-center">
        <svg viewBox="0 0 84 84" className="h-full w-full -rotate-90" aria-hidden="true">
          <circle
            cx="42"
            cy="42"
            r={r}
            fill="none"
            stroke="rgba(0,0,0,0.28)"
            strokeWidth="6.5"
          />
          <circle
            cx="42"
            cy="42"
            r={r}
            fill="none"
            stroke="#FFFFFF"
            strokeWidth="6.5"
            strokeLinecap="round"
            strokeDasharray={circ}
            strokeDashoffset={offset}
            className="transition-[stroke-dashoffset] duration-500 ease-out"
          />
        </svg>
        <div className="absolute text-[20px] font-bold text-white tabular-nums">{pct}%</div>
      </div>

      <div className="w-full truncate text-center text-[10.5px] font-medium text-white/82">
        {system.hasBattery
          ? system.batteryRemainingText || tr(locale, 'system.battery')
          : system.muted
            ? tr(locale, 'system.muted')
            : `${tr(locale, 'system.volume')} ${pct}%`}
      </div>
    </section>
  );
}

// 14. Live Network Speed Meter (158×158)
function formatRate(bps: number): { num: string; unit: string } {
  if (bps < 1024) return { num: `${Math.round(bps)}`, unit: 'B/s' };
  const kb = bps / 1024;
  if (kb < 1024) return { num: kb < 10 ? kb.toFixed(1) : `${Math.round(kb)}`, unit: 'KB/s' };
  const mb = kb / 1024;
  return { num: mb.toFixed(1), unit: 'MB/s' };
}

export function NetworkSpeedWidget({
  system,
  locale,
}: {
  system: SystemStatus;
  locale?: UiLocaleBundle;
}) {
  const down = formatRate(system.netDownBps ?? 0);
  const up = formatRate(system.netUpBps ?? 0);

  const style: CSSProperties = {
    backgroundImage: 'linear-gradient(150deg, #064E3B 0%, #0A1916 100%)',
    boxShadow: 'inset 0 0 0 1px rgba(52,211,153,0.22), 0 16px 34px rgba(0,0,0,0.4)',
  };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.networkSpeed.title')}
      style={style}
      className="flex h-[158px] w-[158px] flex-col justify-between rounded-[26px] p-3.5 text-white"
    >
      <div className="flex items-center justify-between gap-1 text-[11px] font-semibold">
        <div className="flex min-w-0 items-center gap-1.5 text-emerald-200">
          {system.wifiConnected ? (
            <Wifi className="h-3.5 w-3.5 shrink-0 text-emerald-400" />
          ) : (
            <WifiOff className="h-3.5 w-3.5 shrink-0 text-rose-400" />
          )}
          <span className="truncate">
            {system.wifiConnected ? system.wifiSsid : tr(locale, 'system.offline')}
          </span>
        </div>
      </div>

      <div className="space-y-2.5">
        <div className="flex items-center justify-between rounded-[12px] bg-black/28 px-2.5 py-2">
          <ArrowDown className="h-4 w-4 shrink-0 text-emerald-400" />
          <div className="flex items-baseline gap-1 tabular-nums">
            <span className="text-[19px] leading-none font-bold text-white">{down.num}</span>
            <span className="text-[10px] font-semibold text-emerald-200/75">{down.unit}</span>
          </div>
        </div>

        <div className="flex items-center justify-between rounded-[12px] bg-black/28 px-2.5 py-2">
          <ArrowUp className="h-4 w-4 shrink-0 text-amber-300" />
          <div className="flex items-baseline gap-1 tabular-nums">
            <span className="text-[19px] leading-none font-bold text-white">{up.num}</span>
            <span className="text-[10px] font-semibold text-amber-200/75">{up.unit}</span>
          </div>
        </div>
      </div>

      <div className="text-[10px] font-medium text-emerald-100/55">
        {tr(locale, 'widgetLib.networkSpeed.title')}
      </div>
    </section>
  );
}

// 15. Clean Light Matte Storage Drives Widget (330×158)
export function StorageWidget({
  system,
  locale,
}: {
  system: SystemStatus;
  locale?: UiLocaleBundle;
}) {
  const drives = system.drives ?? [];
  const barColors = ['#FF9F0A', '#30D158', '#6366F1', '#EC4899'];

  return (
    <section
      aria-label={tr(locale, 'widgetLib.storage.title')}
      style={MATTE_PAPER_STYLE}
      className="flex h-[158px] w-[330px] flex-col justify-between rounded-[26px] p-3.5 text-slate-900"
    >
      <div className="flex items-center justify-between">
        <div className="flex items-center gap-1.5 text-[12px] font-bold text-slate-800">
          <HardDrive className="h-3.5 w-3.5 text-slate-600" />
          <span>{tr(locale, 'widgetLib.storage.title')}</span>
        </div>
        <span className="text-[10.5px] font-semibold text-slate-400">
          {drives.length > 0 ? `${drives.length} ${tr(locale, 'widgets.drivesCount')}` : ''}
        </span>
      </div>

      <div
        data-no-drag="true"
        className="mt-2 flex-1 space-y-2 overflow-y-auto pr-0.5 [&::-webkit-scrollbar]:w-1 [&::-webkit-scrollbar-thumb]:rounded-full [&::-webkit-scrollbar-thumb]:bg-slate-300"
      >
        {drives.length === 0 ? (
          <div className="flex h-full items-center justify-center text-[11px] text-slate-400">
            C:\
          </div>
        ) : (
          drives.slice(0, 3).map((d, idx) => (
            <button
              key={d.name}
              type="button"
              onClick={() => sertachUIBridge.systemOpenPath(`${d.name}\\`)}
              className="block w-full rounded-[12px] bg-slate-100/90 px-2.5 py-1.5 text-left transition-colors hover:bg-slate-200/80"
            >
              <div className="flex items-center justify-between text-[11px] font-semibold">
                <span className="truncate text-slate-800">
                  {d.name} {d.label ? `(${d.label})` : ''}
                </span>
                <span className="shrink-0 text-slate-500 tabular-nums">
                  {d.usedGb.toFixed(0)} / {d.totalGb.toFixed(0)} GB
                </span>
              </div>
              <div className="mt-1.5 h-[5px] w-full overflow-hidden rounded-full bg-slate-300/70">
                <div
                  className="h-full rounded-full transition-all duration-300"
                  style={{
                    width: `${Math.max(4, d.usedPercent)}%`,
                    backgroundColor: d.usedPercent >= 90 ? '#FF3B30' : barColors[idx % barColors.length],
                  }}
                />
              </div>
            </button>
          ))
        )}
      </div>
    </section>
  );
}

// 16. Colorful Quick Controls 2×2 Widget (158×158)
export function QuickControlsWidget({
  system,
  locale,
}: {
  system: SystemStatus;
  locale?: UiLocaleBundle;
}) {
  return (
    <section
      aria-label={tr(locale, 'widgetLib.quickControls.title')}
      style={MATTE_OBSIDIAN_STYLE}
      className="grid h-[158px] w-[158px] grid-cols-2 gap-2 rounded-[26px] p-3 text-white"
    >
      <button
        type="button"
        onClick={() => sertachUIBridge.toggleMute()}
        title={system.muted ? tr(locale, 'system.muted') : tr(locale, 'system.volume')}
        className={`flex flex-col items-center justify-center gap-1 rounded-[18px] transition-transform active:scale-95 ${
          system.muted
            ? 'bg-rose-500/25 text-rose-200 ring-1 ring-rose-400/35 hover:bg-rose-500/35'
            : 'bg-emerald-500/22 text-emerald-200 ring-1 ring-emerald-400/30 hover:bg-emerald-500/32'
        }`}
      >
        {system.muted ? <VolumeX className="h-5 w-5" /> : <Volume2 className="h-5 w-5" />}
        <span className="text-[10px] font-semibold">
          {system.muted ? tr(locale, 'system.muted') : `${system.volume}%`}
        </span>
      </button>

      <button
        type="button"
        onClick={() => sertachUIBridge.triggerAction('screenshot')}
        title={tr(locale, 'topbar.screenshotAria')}
        className="flex flex-col items-center justify-center gap-1 rounded-[18px] bg-amber-500/22 text-amber-200 ring-1 ring-amber-400/30 transition-transform hover:bg-amber-500/32 active:scale-95"
      >
        <Camera className="h-5 w-5" />
        <span className="text-[10px] font-semibold">{tr(locale, 'widgets.ctrlSnap')}</span>
      </button>

      <button
        type="button"
        onClick={() => sertachUIBridge.systemLockScreen()}
        title={tr(locale, 'widgets.ctrlLock')}
        className="flex flex-col items-center justify-center gap-1 rounded-[18px] bg-indigo-500/22 text-indigo-200 ring-1 ring-indigo-400/30 transition-transform hover:bg-indigo-500/32 active:scale-95"
      >
        <Lock className="h-5 w-5" />
        <span className="text-[10px] font-semibold">{tr(locale, 'widgets.ctrlLock')}</span>
      </button>

      <button
        type="button"
        onClick={() => sertachUIBridge.systemOpenSettings()}
        title={tr(locale, 'widgets.ctrlSettings')}
        className="flex flex-col items-center justify-center gap-1 rounded-[18px] bg-[#242731] text-slate-200 ring-1 ring-white/12 transition-transform hover:bg-[#2E3240] active:scale-95"
      >
        <Settings className="h-5 w-5" />
        <span className="text-[10px] font-semibold">{tr(locale, 'widgets.ctrlSettings')}</span>
      </button>
    </section>
  );
}
