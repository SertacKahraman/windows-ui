import { useEffect, useRef, useState } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import {
  BatteryCharging,
  ChevronUp,
  MonitorSmartphone,
  Scissors,
  Volume1,
  Volume2,
  VolumeX,
  Wifi,
  WifiOff,
} from 'lucide-react';
import type { SystemStatus } from '../../bridge/types';
import { harmonyBridge } from '../../bridge/harmonyBridge';
import type { LiveClock } from '../../hooks/useClock';

interface RightTrayProps {
  system: SystemStatus;
  clock: LiveClock;
  theme: 'dark' | 'light';
  isNativeHost: boolean;
  floatingContrast?: boolean;
}

export function RightTray({
  system,
  clock,
  theme,
  isNativeHost,
  floatingContrast = false,
}: RightTrayProps) {
  const [trayOpen, setTrayOpen] = useState(false);
  const [volumeHudVisible, setVolumeHudVisible] = useState(false);
  const trayRef = useRef<HTMLDivElement>(null);
  const volumeTimerRef = useRef<number | null>(null);
  const isDark = theme === 'dark';

  useEffect(() => {
    const handleOutside = (event: MouseEvent) => {
      if (trayRef.current && !trayRef.current.contains(event.target as Node)) {
        setTrayOpen(false);
      }
    };
    const handleEsc = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setTrayOpen(false);
    };
    window.addEventListener('mousedown', handleOutside);
    window.addEventListener('keydown', handleEsc);
    return () => {
      window.removeEventListener('mousedown', handleOutside);
      window.removeEventListener('keydown', handleEsc);
      if (volumeTimerRef.current) window.clearTimeout(volumeTimerRef.current);
    };
  }, []);

  const handleVolumeWheel = (event: React.WheelEvent<HTMLButtonElement>) => {
    const delta = event.deltaY < 0 ? 4 : -4;
    const nextVol = Math.max(0, Math.min(100, system.volume + delta));
    harmonyBridge.setVolume(nextVol);

    if (isNativeHost) {
      const rect = event.currentTarget.getBoundingClientRect();
      harmonyBridge.showNativeVolumeHud(
        nextVol,
        nextVol === 0,
        rect.left + rect.width / 2
      );
      return;
    }

    setVolumeHudVisible(true);
    if (volumeTimerRef.current) window.clearTimeout(volumeTimerRef.current);
    volumeTimerRef.current = window.setTimeout(() => {
      setVolumeHudVisible(false);
    }, 1100);
  };

  const iconBtnClass = isDark
    ? 'text-white/84 hover:bg-white/10 hover:text-white'
    : 'text-slate-800/85 hover:bg-slate-900/8 hover:text-slate-950';

  const VolumeIcon =
    system.muted || system.volume === 0
      ? VolumeX
      : system.volume < 45
        ? Volume1
        : Volume2;

  const accentDotMap = {
    emerald: 'bg-emerald-400',
    violet: 'bg-indigo-400',
    blue: 'bg-sky-400',
    amber: 'bg-amber-400',
  };

  return (
    <div
      className={`flex items-center justify-end gap-0.5 pr-3 whitespace-nowrap transition-[color,filter] duration-300 ${
        floatingContrast
          ? isDark
            ? 'harmony-float-fg-dark'
            : 'harmony-float-fg-light'
          : ''
      }`}
    >
      {/* Hidden Tray Overflow Chevron (^) */}
      <div ref={trayRef} className="relative">
        <button
          type="button"
          aria-label="HarmonyShell menüsü ve gizli simgeler"
          aria-expanded={trayOpen}
          title="HarmonyShell Ayarları & Görev Çubuğu"
          onClick={(event) => {
            if (isNativeHost) {
              const rect = event.currentTarget.getBoundingClientRect();
              harmonyBridge.openNativeTrayMenu(rect.left + rect.width / 2);
              return;
            }
            setTrayOpen((prev) => !prev);
          }}
          className={`flex h-8 w-7 items-center justify-center rounded-lg transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 ${iconBtnClass}`}
        >
          <ChevronUp
            className={`h-[14px] w-[14px] transition-transform duration-200 ${
              trayOpen ? 'rotate-180' : ''
            }`}
            aria-hidden="true"
          />
        </button>

        <AnimatePresence>
          {!isNativeHost && trayOpen && (
            <motion.div
              role="dialog"
              aria-label="Gizli simgeler"
              initial={{ opacity: 0, y: 8, scale: 0.95 }}
              animate={{ opacity: 1, y: 0, scale: 1 }}
              exit={{ opacity: 0, y: 6, scale: 0.96 }}
              transition={{ type: 'spring', stiffness: 480, damping: 32 }}
              className={`absolute right-0 bottom-11 z-50 w-56 rounded-2xl p-2 ${
                isDark ? 'harmony-popover-dark' : 'harmony-popover-light'
              }`}
            >
              <div
                className={`mb-1.5 px-2 text-[11px] font-medium ${
                  isDark ? 'text-white/55' : 'text-slate-500'
                }`}
              >
                Arka Plan Uygulamaları
              </div>
              <div className="grid grid-cols-1 gap-0.5">
                {system.hiddenTrayApps.map((item) => (
                  <button
                    key={item.id}
                    type="button"
                    onClick={() => {
                      harmonyBridge.triggerAction('tray-item', item.name);
                      setTrayOpen(false);
                    }}
                    className={`flex items-center justify-between rounded-xl px-2.5 py-1.5 text-left text-[12px] transition-colors ${
                      isDark ? 'hover:bg-white/10' : 'hover:bg-slate-900/7'
                    }`}
                  >
                    <span className="flex items-center gap-2">
                      <span
                        className={`h-2 w-2 rounded-full ${accentDotMap[item.accent]}`}
                      />
                      <span>{item.name}</span>
                    </span>
                    <span
                      className={`text-[10.5px] ${
                        isDark ? 'text-white/50' : 'text-slate-500'
                      }`}
                    >
                      {item.status}
                    </span>
                  </button>
                ))}
              </div>
            </motion.div>
          )}
        </AnimatePresence>
      </div>

      {/* Quick Utility Icons (Screenshot + Screen Projection) */}
      <button
        type="button"
        aria-label="Ekran görüntüsü al"
        title="Ekran Alıntısı"
        onClick={() => harmonyBridge.triggerAction('screenshot')}
        className={`flex h-8 w-7 items-center justify-center rounded-lg transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 ${iconBtnClass}`}
      >
        <Scissors className="h-[14px] w-[14px] stroke-[1.75]" aria-hidden="true" />
      </button>

      <button
        type="button"
        aria-label="Çoklu ekran yansıtma"
        title="Ekran Yansıtma / Cihazlar"
        onClick={() => harmonyBridge.triggerAction('projection')}
        className={`flex h-8 w-7 items-center justify-center rounded-lg transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 ${iconBtnClass}`}
      >
        <MonitorSmartphone
          className="h-[14.5px] w-[14.5px] stroke-[1.75]"
          aria-hidden="true"
        />
      </button>

      {/* Keyboard Input Layout Indicator (TR / EN) */}
      <button
        type="button"
        aria-label={`Klavye dili ${system.keyboardLayout}, değiştirmek için tıklayın`}
        title="Klavye düzenini değiştir (TR / EN)"
        onClick={() => harmonyBridge.cycleKeyboardLayout()}
        className={`flex h-8 min-w-[28px] items-center justify-center rounded-lg px-1.5 text-[11.5px] font-medium tracking-wide transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 ${iconBtnClass}`}
      >
        {system.keyboardLayout}
      </button>

      {/* Unified System Status Capsule (Wi-Fi, Volume, Battery) */}
      <div className="relative flex items-center">
        <AnimatePresence>
          {volumeHudVisible && (
            <motion.div
              initial={{ opacity: 0, y: 6, scale: 0.94 }}
              animate={{ opacity: 1, y: 0, scale: 1 }}
              exit={{ opacity: 0, y: 4, scale: 0.95 }}
              className={`pointer-events-none absolute -top-11 left-1/2 z-40 flex -translate-x-1/2 items-center gap-2 whitespace-nowrap rounded-xl px-2.5 py-1 text-[11.5px] font-medium tabular-nums ${
                isDark ? 'harmony-popover-dark' : 'harmony-popover-light'
              }`}
            >
              <VolumeIcon className="h-3.5 w-3.5" aria-hidden="true" />
              <div
                className={`h-1 w-14 overflow-hidden rounded-full ${
                  isDark ? 'bg-white/20' : 'bg-slate-900/15'
                }`}
              >
                <div
                  className="h-full rounded-full bg-sky-400 transition-all duration-75"
                  style={{ width: `${system.muted ? 0 : system.volume}%` }}
                />
              </div>
              <span>{system.muted ? '0%' : `${system.volume}%`}</span>
            </motion.div>
          )}
        </AnimatePresence>

        <div
          className={`flex h-8 items-center gap-0.5 rounded-lg px-1 transition-colors ${
            isDark ? 'hover:bg-white/10' : 'hover:bg-slate-900/8'
          }`}
        >
          <button
            type="button"
            aria-label={
              system.wifiConnected
                ? `Wi-Fi bağlı: ${system.wifiSsid}`
                : 'Wi-Fi kapalı'
            }
            title={
              system.wifiConnected
                ? `Wi-Fi: ${system.wifiSsid} (Bağlı — aç/kapat)`
                : 'Wi-Fi: Bağlı değil (tıklayıp bağlan)'
            }
            onClick={() => harmonyBridge.toggleWifi()}
            className="flex h-7 w-6 items-center justify-center rounded-md focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70"
          >
            {system.wifiConnected ? (
              <Wifi className="h-[14.5px] w-[14.5px] stroke-[1.85]" aria-hidden="true" />
            ) : (
              <WifiOff
                className="h-[14.5px] w-[14.5px] stroke-[1.85] opacity-55"
                aria-hidden="true"
              />
            )}
          </button>

          <button
            type="button"
            aria-label={`Ses seviyesi yüzde ${system.muted ? 0 : system.volume}`}
            title={`Ses: %${system.muted ? 0 : system.volume} (Tıkla: sessiz, Tekerlek: ayarla)`}
            onClick={() => harmonyBridge.toggleMute()}
            onWheel={handleVolumeWheel}
            className="flex h-7 w-6 items-center justify-center rounded-md focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70"
          >
            <VolumeIcon className="h-[15px] w-[15px] stroke-[1.85]" aria-hidden="true" />
          </button>

          {system.hasBattery && (
            <button
              type="button"
              aria-label={`Pil yüzde ${system.batteryPercent}${system.batteryCharging ? ', şarj oluyor' : ''}`}
              title={`Pil: %${system.batteryPercent} • ${system.batteryRemainingText}`}
              onClick={() => harmonyBridge.triggerAction('control-center')}
              className="flex h-7 items-center gap-1 rounded-md px-1 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70"
            >
              {system.batteryCharging ? (
                <BatteryCharging
                  className="h-[16px] w-[16px] stroke-[1.85] text-emerald-400"
                  aria-hidden="true"
                />
              ) : (
                <span
                  aria-hidden="true"
                  className={`relative flex h-[11px] w-[20px] items-center rounded-[3px] border p-[1.5px] ${
                    isDark ? 'border-white/75' : 'border-slate-700/80'
                  }`}
                >
                  <span
                    className={`h-full rounded-[1.5px] ${
                      system.batteryPercent <= 20
                        ? 'bg-rose-400'
                        : isDark
                          ? 'bg-white'
                          : 'bg-slate-800'
                    }`}
                    style={{ width: `${system.batteryPercent}%` }}
                  />
                  <span
                    className={`absolute -right-[3px] h-[5px] w-[1.8px] rounded-r-sm ${
                      isDark ? 'bg-white/75' : 'bg-slate-700/80'
                    }`}
                  />
                </span>
              )}
            </button>
          )}
        </div>
      </div>

      {/* 2-Line Compact Clock & Date (exact HarmonyOS PC lower-right format) */}
      <button
        type="button"
        aria-label={`Saat ${clock.time}, ${clock.dateFull}`}
        title={clock.dateFull}
        onClick={() => harmonyBridge.triggerAction('calendar')}
        className={`flex h-9 flex-col items-end justify-center rounded-lg px-2 text-right tabular-nums transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 ${iconBtnClass}`}
      >
        <span className="text-[11.5px] leading-[1.15] font-medium">
          {clock.time}
        </span>
        <span
          className={`text-[10.5px] leading-[1.15] ${
            isDark ? 'text-white/72' : 'text-slate-600'
          }`}
        >
          {clock.dateShort}
        </span>
      </button>

      {/* Far-Right Luminous Celia / Smart Assistant Ring */}
      <motion.button
        type="button"
        aria-label="HarmonyShell Hızlı Menü"
        title="HarmonyShell Ayarları & Çıkış"
        onClick={(event) => {
          const rect = event.currentTarget.getBoundingClientRect();
          harmonyBridge.triggerAction('celia', undefined, rect.left + rect.width / 2);
        }}
        whileHover={{ scale: 1.1 }}
        whileTap={{ scale: 0.9 }}
        transition={{ type: 'spring', stiffness: 460, damping: 28 }}
        className={`ml-0.5 flex h-8 w-8 items-center justify-center rounded-full transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 ${
          isDark ? 'hover:bg-white/10' : 'hover:bg-slate-900/8'
        }`}
      >
        <span className="relative flex h-[19px] w-[19px] items-center justify-center rounded-full p-[2.2px]">
          <span
            aria-hidden="true"
            className="celia-ring-glow absolute inset-0 rounded-full opacity-95"
          />
          <span
            aria-hidden="true"
            className="celia-ring-glow absolute -inset-[1px] rounded-full opacity-40 blur-[3px]"
          />
          <span
            aria-hidden="true"
            className={`relative h-full w-full rounded-full ${
              isDark ? 'bg-[#101522]' : 'bg-[#EEF2FA]'
            }`}
          />
        </span>
      </motion.button>
    </div>
  );
}
