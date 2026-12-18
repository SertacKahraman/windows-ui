import { AnimatePresence, motion } from 'framer-motion';
import {
  ChevronDown,
  EthernetPort,
  LayoutGrid,
  Music,
  Pause,
  Play,
  Scissors,
  Search,
  Volume1,
  Volume2,
  VolumeX,
  WifiOff,
  Zap,
} from 'lucide-react';
import { sertachUIBridge } from '../../bridge/sertachUIBridge';
import type { SertachUIState, ShellThemeMode } from '../../bridge/types';
import { useClock } from '../../hooks/useClock';
import { getLocaleCulture, tr } from '../../i18n/i18n';

interface SertachUITopBarProps {
  shell: SertachUIState;
  theme: ShellThemeMode;
}

export function SertachUITopBar({ shell, theme }: SertachUITopBarProps) {
  const clock = useClock(getLocaleCulture(shell.locale));
  const t = (key: string, ...args: Array<string | number>) => tr(shell.locale, key, ...args);

  const inverted = Boolean(shell.settings.invertedLayout);
  const isAdaptive = shell.isNativeHost && theme === 'adaptive';
  const isFloatingTransparent =
    shell.isNativeHost && (theme === 'adaptive' || theme === 'scrim');

  const staticFg: 'dark' | 'light' = theme === 'light' ? 'light' : 'dark';
  const rightTheme = isAdaptive ? shell.topAdaptiveZones.right : staticFg;
  const isRightDarkBg = rightTheme === 'dark';

  const surfaceClass = shell.isNativeHost
    ? theme === 'light'
      ? inverted
        ? 'sertachui-bar-native-light'
        : 'sertachui-topbar-native-light'
      : theme === 'dark'
        ? inverted
          ? 'sertachui-bar-native-dark'
          : 'sertachui-topbar-native-dark'
        : theme === 'scrim'
          ? inverted
            ? 'sertachui-bar-native-scrim'
            : 'sertachui-topbar-native-scrim'
          : 'sertachui-bar-native-adaptive'
    : theme === 'light'
      ? `sertachui-bar-light ${inverted ? 'border-t border-b-0' : 'border-t-0 border-b'}`
      : `sertachui-bar-dark ${inverted ? 'border-t border-b-0' : 'border-t-0 border-b'}`;

  const rightBtnClass = isRightDarkBg
    ? 'hover:bg-white/14 active:bg-white/22'
    : 'hover:bg-slate-900/10 active:bg-slate-900/16';

  const { system, media } = shell;
  const VolumeIcon =
    system.muted || system.volume === 0
      ? VolumeX
      : system.volume < 45
        ? Volume1
        : Volume2;

  const handleVolumeWheel = (event: React.WheelEvent<HTMLButtonElement>) => {
    const delta = event.deltaY < 0 ? 4 : -4;
    const nextVol = Math.max(0, Math.min(100, system.volume + delta));
    sertachUIBridge.setVolume(nextVol);
    if (shell.isNativeHost) {
      const rect = event.currentTarget.getBoundingClientRect();
      sertachUIBridge.showNativeVolumeHud(
        nextVol,
        nextVol === 0,
        rect.left + rect.width / 2,
        true
      );
    }
  };

  const showTopTooltip = (
    label: string,
    event: React.MouseEvent<HTMLElement>
  ) => {
    if (!shell.isNativeHost) return;
    const rect = event.currentTarget.getBoundingClientRect();
    sertachUIBridge.showNativeTooltip(label, null, rect.left + rect.width / 2, true);
  };

  const hideTopTooltip = () => {
    if (shell.isNativeHost) sertachUIBridge.hideNativeTooltip();
  };

  return (
    <header
      role="banner"
      aria-label={inverted ? t('topbar.ariaBottom') : t('topbar.ariaTop')}
      className={`fixed ${inverted ? 'bottom-0' : 'top-0'} right-0 left-0 z-30 grid ${
        shell.isNativeHost ? 'h-full' : 'h-[26px]'
      } grid-cols-[1fr_auto_1fr] items-center px-2.5 text-[12px] tracking-[-0.01em] select-none ${surfaceClass}`}
    >
      {/* Left Zone: Clean open breathing room */}
      <div aria-hidden="true" />

      {/* Center Zone: Native WPF single-window DynamicIsland renders directly here in WebView2 host mode */}
      <div className="flex h-full items-start justify-center">
        <AnimatePresence mode="wait">
          {!shell.isNativeHost && !shell.islandExpanded && (
            <motion.button
              key={media.hasMedia ? 'island-active' : 'island-idle'}
              type="button"
              layout
              aria-label={
                media.hasMedia
                  ? `Dinamik Ada: ${media.title} — kontroller için tıklayın veya üzerine gelin`
                  : 'Dinamik Ada (Medya bekleniyor)'
              }
              onMouseEnter={() => {
                if (media.hasMedia) sertachUIBridge.expandIsland();
              }}
              onClick={() => {
                if (media.hasMedia) sertachUIBridge.expandIsland();
              }}
              initial={{ opacity: 0.75, scaleX: 0.88 }}
              animate={{ opacity: 1, scaleX: 1 }}
              exit={{ opacity: 0, scaleX: 0.92 }}
              transition={{ type: 'spring', stiffness: 460, damping: 34 }}
              className={`group relative flex items-center justify-center overflow-hidden rounded-t-none rounded-b-[13px] border-x border-b border-t-0 border-white/14 bg-[#1B1918]/92 text-white shadow-[0_3px_12px_rgba(0,0,0,0.44)] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${
                media.hasMedia
                  ? 'h-[24px] max-w-[290px] min-w-[175px] cursor-pointer gap-2 px-3'
                  : 'h-[20px] w-[104px] cursor-default px-3'
              }`}
            >
              {media.hasMedia ? (
                <>
                  {/* Crisp Album / YouTube Thumbnail */}
                  <span className="relative flex h-[15px] w-[15px] shrink-0 items-center justify-center overflow-hidden rounded-[4px] bg-white/12">
                    {media.thumbnailDataUrl || media.siteIconDataUrl ? (
                      <img
                        src={media.thumbnailDataUrl || media.siteIconDataUrl}
                        alt=""
                        draggable={false}
                        className={`h-full w-full ${media.thumbnailDataUrl ? 'object-cover' : 'object-contain'}`}
                      />
                    ) : (
                      <Music className="h-[9.5px] w-[9.5px] text-white/80" aria-hidden="true" />
                    )}
                  </span>

                  {/* Track Title */}
                  <span className="relative truncate text-[11.5px] font-medium text-white/95">
                    {media.title}
                  </span>

                  {/* Minimalist monochrome silver waveform matching expanded card */}
                  {media.isPlaying ? (
                    <span
                      aria-hidden="true"
                      className="relative flex h-[10px] shrink-0 items-center gap-[1.5px] pl-0.5"
                    >
                      <span
                        className="media-eq-bar h-[5px] w-[2px] rounded-full bg-white/65"
                        style={{ animationDelay: '0ms' }}
                      />
                      <span
                        className="media-eq-bar h-[10px] w-[2px] rounded-full bg-white/85"
                        style={{ animationDelay: '180ms' }}
                      />
                      <span
                        className="media-eq-bar h-[7px] w-[2px] rounded-full bg-white/75"
                        style={{ animationDelay: '340ms' }}
                      />
                      <span
                        className="media-eq-bar h-[4px] w-[2px] rounded-full bg-white/60"
                        style={{ animationDelay: '480ms' }}
                      />
                    </span>
                  ) : (
                    <span className="relative flex shrink-0 items-center text-white/60">
                      {media.isPlaying ? (
                        <Pause className="h-[10px] w-[10px] fill-current" aria-hidden="true" />
                      ) : (
                        <Play className="h-[10px] w-[10px] fill-current" aria-hidden="true" />
                      )}
                    </span>
                  )}
                </>
              ) : (
                /* Idle minimalist pill silhouette */
                <span
                  aria-hidden="true"
                  className="h-[3.5px] w-[22px] rounded-full bg-white/16"
                />
              )}
            </motion.button>
          )}
        </AnimatePresence>
      </div>

      {/* Right Zone: Clean macOS Status Strip adapted to Windows */}
      <div
        className={`flex items-center justify-end gap-0.5 whitespace-nowrap transition-[color,filter] duration-300 ${
          isFloatingTransparent
            ? isRightDarkBg
              ? 'sertachui-float-fg-dark'
              : 'sertachui-float-fg-light'
            : isRightDarkBg
              ? 'text-white/94'
              : 'text-slate-900/92'
        }`}
      >
        {/* SertachUI Quick Settings & Exit Menu */}
        <button
          type="button"
          aria-label={t('topbar.sertachUISettingsTooltip')}
          onMouseEnter={(e) => showTopTooltip(t('topbar.sertachUISettingsTooltip'), e)}
          onMouseLeave={hideTopTooltip}
          onClick={(e) => {
            const rect = e.currentTarget.getBoundingClientRect();
            sertachUIBridge.openNativeTrayMenu(rect.left + rect.width / 2, true);
          }}
          className={`flex h-[20px] w-[23px] items-center justify-center rounded-[5px] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
        >
          <img
            src={isRightDarkBg ? '/sertach-ui-logo-white.png' : '/sertach-ui-logo-black.png'}
            alt=""
            aria-hidden="true"
            draggable={false}
            className="h-[15px] w-[15px] object-contain"
          />
        </button>

        {/* Desktop Widget Library (1-click) */}
        <button
          type="button"
          aria-label={t('widgetLib.modalTitle')}
          onMouseEnter={(e) => showTopTooltip(t('widgetLib.modalTitle'), e)}
          onMouseLeave={hideTopTooltip}
          onClick={() => {
            hideTopTooltip();
            sertachUIBridge.triggerAction('widget-gallery', undefined, undefined, true);
          }}
          className={`flex h-[20px] w-[23px] items-center justify-center rounded-[5px] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
        >
          <LayoutGrid className="h-[12px] w-[12px] stroke-[2]" aria-hidden="true" />
        </button>

        {/* Real Windows 11 System Tray Overflow Chevron */}
        <button
          type="button"
          aria-label={t('topbar.systemTrayAria')}
          onClick={(e) => {
            const rect = e.currentTarget.getBoundingClientRect();
            sertachUIBridge.triggerAction(
              'system-tray',
              undefined,
              rect.left + rect.width / 2,
              true
            );
          }}
          className={`flex h-[20px] w-[23px] items-center justify-center rounded-[5px] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
        >
          <ChevronDown
            className={`h-[13px] w-[13px] stroke-[2] transition-transform duration-200 ${
              inverted ? 'rotate-180' : ''
            }`}
            aria-hidden="true"
          />
        </button>

        {/* Screenshot (Windows Snipping Tool) */}
        <button
          type="button"
          aria-label={t('topbar.screenshotAria')}
          onMouseEnter={(e) => showTopTooltip(t('topbar.screenshotTooltip'), e)}
          onMouseLeave={hideTopTooltip}
          onClick={() => {
            hideTopTooltip();
            sertachUIBridge.triggerAction('screenshot', undefined, undefined, true);
          }}
          className={`flex h-[20px] w-[25px] items-center justify-center rounded-[5px] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
        >
          <Scissors className="h-[13px] w-[13px] stroke-[2]" aria-hidden="true" />
        </button>

        {/* Volume */}
        <button
          type="button"
          aria-label={t('topbar.volumeAria', system.muted ? 0 : system.volume)}
          onMouseEnter={(e) =>
            showTopTooltip(
              t('topbar.volumeTooltip', system.muted ? 0 : system.volume),
              e
            )
          }
          onMouseLeave={hideTopTooltip}
          onClick={(e) => {
            const rect = e.currentTarget.getBoundingClientRect();
            sertachUIBridge.triggerAction('tray-item', 'volume', rect.left + rect.width / 2, true);
          }}
          onContextMenu={(e) => {
            e.preventDefault();
            sertachUIBridge.toggleMute();
          }}
          onWheel={handleVolumeWheel}
          className={`flex h-[20px] w-[25px] items-center justify-center rounded-[5px] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
        >
          <VolumeIcon className="h-[13.5px] w-[13.5px] stroke-[1.9]" aria-hidden="true" />
        </button>

        {/* macOS-style horizontal battery pill */}
        {system.hasBattery && (
          <button
            type="button"
            aria-label={t('topbar.batteryAria', system.batteryPercent)}
            onMouseEnter={(e) =>
              showTopTooltip(
                t('topbar.batteryTooltip', system.batteryPercent, system.batteryRemainingText),
                e
              )
            }
            onMouseLeave={hideTopTooltip}
            onClick={(e) => {
              const rect = e.currentTarget.getBoundingClientRect();
              sertachUIBridge.triggerAction('tray-item', 'battery', rect.left + rect.width / 2, true);
            }}
            className={`flex h-[20px] items-center gap-1 rounded-[5px] px-1.5 transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
          >
            <span
              aria-hidden="true"
              className={`relative flex h-[10.5px] w-[21px] items-center rounded-[3px] border p-[1.5px] ${
                isRightDarkBg ? 'border-white/75' : 'border-slate-900/70'
              }`}
            >
              <span
                className={`h-full rounded-[1.5px] ${
                  system.batteryPercent <= 20
                    ? 'bg-rose-400'
                    : system.batteryCharging
                      ? 'bg-emerald-400'
                      : isRightDarkBg
                        ? 'bg-white'
                        : 'bg-slate-900'
                }`}
                style={{ width: `${system.batteryPercent}%` }}
              />
              <span
                className={`absolute -right-[3px] h-[4.5px] w-[1.8px] rounded-r-sm ${
                  isRightDarkBg ? 'bg-white/75' : 'bg-slate-900/70'
                }`}
              />
            </span>
            {system.batteryCharging && (
              <Zap
                className="h-[10px] w-[10px] fill-current text-emerald-400"
                aria-hidden="true"
              />
            )}
          </button>
        )}

        {/* Dynamic Network Indicator: Disconnected / Ethernet / 4-level Wi-Fi Signal */}
        {(() => {
          const netType =
            system.networkType ?? (system.wifiConnected ? 'wifi' : 'none');
          const signalPct = system.wifiSignalPercent ?? 0;
          const strength = system.wifiStrength ?? 0;
          const netTooltip =
            netType === 'ethernet'
              ? t('system.ethernetWired')
              : netType === 'wifi' && system.wifiConnected
                ? signalPct > 0
                  ? t('topbar.wifiTooltipSignal', system.wifiSsid, signalPct)
                  : t('topbar.wifiTooltip', system.wifiSsid)
                : t('system.noInternetConnection');
          return (
            <button
              type="button"
              aria-label={netTooltip}
              onMouseEnter={(e) => showTopTooltip(netTooltip, e)}
              onMouseLeave={hideTopTooltip}
              onClick={(e) => {
                const rect = e.currentTarget.getBoundingClientRect();
                sertachUIBridge.triggerAction(
                  'tray-item',
                  'wifi',
                  rect.left + rect.width / 2,
                  true
                );
              }}
              className={`flex h-[20px] w-[25px] items-center justify-center rounded-[5px] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
            >
              {netType === 'ethernet' ? (
                <EthernetPort
                  className="h-[13.5px] w-[13.5px] stroke-[2]"
                  aria-hidden="true"
                />
              ) : netType === 'wifi' && system.wifiConnected ? (
                /* Exact Lucide 24x24 concentric Wi-Fi geometry matching neighbor icons, with dynamic signal arcs */
                <svg
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  className="h-[13.5px] w-[13.5px]"
                  aria-hidden="true"
                >
                  <path
                    d="M2 8.82a15 15 0 0 1 20 0"
                    opacity={strength >= 3 ? 1 : 0.24}
                  />
                  <path
                    d="M5 12.859a10 10 0 0 1 14 0"
                    opacity={strength >= 2 ? 1 : 0.24}
                  />
                  <path
                    d="M8.5 16.429a5 5 0 0 1 7 0"
                    opacity={strength >= 1 ? 1 : 0.24}
                  />
                  <path d="M12 20h.01" />
                </svg>
              ) : (
                <WifiOff
                  className="h-[13.5px] w-[13.5px] stroke-[2] opacity-75"
                  aria-hidden="true"
                />
              )}
            </button>
          );
        })()}

        {/* Spotlight / Windows Search */}
        <button
          type="button"
          aria-label={t('topbar.searchAria')}
          onMouseEnter={(e) => showTopTooltip(t('topbar.searchTooltip'), e)}
          onMouseLeave={hideTopTooltip}
          onClick={(e) => {
            const rect = e.currentTarget.getBoundingClientRect();
            sertachUIBridge.triggerAction('search', undefined, rect.left + rect.width / 2, true);
          }}
          className={`flex h-[20px] w-[25px] items-center justify-center rounded-[5px] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
        >
          <Search className="h-[13px] w-[13px] stroke-[2.1]" aria-hidden="true" />
        </button>

        {/* macOS Control Center Icon */}
        <button
          type="button"
          aria-label={t('topbar.controlCenterAria')}
          onMouseEnter={(e) => showTopTooltip(t('topbar.controlCenterTooltip'), e)}
          onMouseLeave={hideTopTooltip}
          onClick={(e) => {
            const rect = e.currentTarget.getBoundingClientRect();
            sertachUIBridge.triggerAction(
              'control-center',
              undefined,
              rect.left + rect.width / 2,
              true
            );
          }}
          className={`flex h-[20px] w-[25px] items-center justify-center rounded-[5px] transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
        >
          <svg viewBox="0 0 18 18" className="h-[13.5px] w-[13.5px]" aria-hidden="true">
            <rect
              x="2"
              y="3"
              width="14"
              height="5"
              rx="2.5"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.4"
            />
            <circle cx="5.2" cy="5.5" r="1.45" fill="currentColor" />
            <rect
              x="2"
              y="10"
              width="14"
              height="5"
              rx="2.5"
              fill="currentColor"
              fillOpacity="0.28"
              stroke="currentColor"
              strokeWidth="1.4"
            />
            <circle cx="12.8" cy="12.5" r="1.45" fill="currentColor" />
          </svg>
        </button>

        {/* Single-line macOS Date & Clock */}
        <button
          type="button"
          aria-label={t('topbar.clockAria', clock.dateFull, clock.time)}
          onMouseEnter={(e) => showTopTooltip(clock.dateFull, e)}
          onMouseLeave={hideTopTooltip}
          onClick={(e) => {
            const rect = e.currentTarget.getBoundingClientRect();
            sertachUIBridge.triggerAction('calendar', undefined, rect.left + rect.width / 2, true);
          }}
          className={`flex h-[20px] items-center rounded-[5px] px-1.5 text-[12px] font-medium tabular-nums transition-colors focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-sky-400 ${rightBtnClass}`}
        >
          {clock.macDateTime}
        </button>
      </div>
    </header>
  );
}
