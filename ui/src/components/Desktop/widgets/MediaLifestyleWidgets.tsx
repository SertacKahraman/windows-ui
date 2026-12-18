import { useEffect, useId, useState, type CSSProperties } from 'react';
import {
  ChevronLeft,
  ChevronRight,
  FolderOpen,
  Image as ImageIcon,
  Music,
  RotateCcw,
} from 'lucide-react';
import { sertachUIBridge } from '../../../bridge/sertachUIBridge';
import type { MediaSessionInfo, UiLocaleBundle } from '../../../bridge/types';
import { tr } from '../../../i18n/i18n';
import { MATTE_OBSIDIAN_STYLE } from './widgetRegistry';

function formatMediaClock(sec: number): string {
  const safe = Math.max(0, Math.floor(sec));
  const mins = Math.floor(safe / 60);
  const secs = safe % 60;
  return `${mins}:${String(secs).padStart(2, '0')}`;
}

function FeatherRewindIcon() {
  return (
    <svg viewBox="0 0 26 16" className="h-[14px] w-[22px]" aria-hidden="true">
      <path
        d="M11.6 1.8c.7-.45 1.6.05 1.6.88v10.64c0 .83-.9 1.33-1.6.88L2.5 8.88a1.02 1.02 0 0 1 0-1.76L11.6 1.8Zm11.2 0c.7-.45 1.6.05 1.6.88v10.64c0 .83-.9 1.33-1.6.88l-9.1-5.32a1.02 1.02 0 0 1 0-1.76l9.1-5.32Z"
        fill="currentColor"
      />
    </svg>
  );
}

function FeatherForwardIcon() {
  return (
    <svg viewBox="0 0 26 16" className="h-[14px] w-[22px]" aria-hidden="true">
      <path
        d="M3.2 1.8c-.7-.45-1.6.05-1.6.88v10.64c0 .83.9 1.33 1.6.88l9.1-5.32a1.02 1.02 0 0 0 0-1.76L3.2 1.8Zm11.2 0c-.7-.45-1.6.05-1.6.88v10.64c0 .83.9 1.33 1.6.88l9.1-5.32a1.02 1.02 0 0 0 0-1.76l-9.1-5.32Z"
        fill="currentColor"
      />
    </svg>
  );
}

function FeatherPlayPauseIcon({ playing }: { playing: boolean }) {
  if (playing) {
    return (
      <svg viewBox="0 0 18 20" className="h-[17px] w-[16px]" aria-hidden="true">
        <rect x="2.5" y="1.5" width="4.6" height="17" rx="2.1" fill="currentColor" />
        <rect x="10.9" y="1.5" width="4.6" height="17" rx="2.1" fill="currentColor" />
      </svg>
    );
  }
  return (
    <svg viewBox="0 0 18 20" className="h-[17px] w-[16px] translate-x-[1px]" aria-hidden="true">
      <path
        d="M3.2 2.2c0-1.05 1.15-1.7 2.05-1.15l11.1 7.8a1.38 1.38 0 0 1 0 2.3l-11.1 7.8c-.9.55-2.05-.1-2.05-1.15V2.2Z"
        fill="currentColor"
      />
    </svg>
  );
}

function hexToRgb(hex: string): { r: number; g: number; b: number } {
  const clean = hex.trim().replace(/^#/, '');
  if (/^[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$/.test(clean)) {
    return {
      r: parseInt(clean.slice(0, 2), 16),
      g: parseInt(clean.slice(2, 4), 16),
      b: parseInt(clean.slice(4, 6), 16),
    };
  }
  return { r: 108, g: 82, b: 224 };
}

// 23. BetterMacWidgets-Style Liquid Glass Now Playing Card (330×158)
export function NowPlayingWidget({
  media,
  locale,
}: {
  media?: MediaSessionInfo;
  locale?: UiLocaleBundle;
}) {
  const uid = useId().replace(/:/g, '');
  const hasMedia = Boolean(media?.hasMedia);
  const accent = media?.accentHex || '#6C52E0';
  const { r, g, b } = hexToRgb(accent);
  const syncedPos = media?.positionSeconds ?? 0;
  const duration = media?.durationSeconds ?? 0;
  const isPlaying = Boolean(media?.isPlaying);
  const siteIconDataUrl = media?.siteIconDataUrl;

  const [livePos, setLivePos] = useState(syncedPos);

  useEffect(() => {
    setLivePos(syncedPos);
  }, [syncedPos, media?.title]);

  useEffect(() => {
    if (!hasMedia || !isPlaying || duration <= 1) return;
    const id = window.setInterval(() => {
      setLivePos((p) => Math.min(duration, p + 1));
    }, 1000);
    return () => window.clearInterval(id);
  }, [hasMedia, isPlaying, duration]);

  const progressPct =
    duration > 1 ? Math.max(0, Math.min(100, (livePos / duration) * 100)) : 0;
  const remaining = duration > 1 ? Math.max(0, duration - livePos) : 0;

  const rimGradId = `np-rim-grad-${uid}`;
  const innerRimGradId = `np-inner-rim-${uid}`;

  const cardStyle: CSSProperties = {
    backgroundColor: 'transparent',
    boxShadow: '0 18px 42px rgba(0,0,0,0.36), 0 4px 12px rgba(0,0,0,0.22)',
  };

  const rightGlassStyle: CSSProperties = {
    backdropFilter: 'blur(26px) saturate(195%) brightness(1.06)',
    WebkitBackdropFilter: 'blur(26px) saturate(195%) brightness(1.06)',
    maskImage:
      'linear-gradient(to right, rgba(0,0,0,0) 28%, rgba(0,0,0,0.72) 46%, rgba(0,0,0,1) 58%, rgba(0,0,0,1) 100%)',
    WebkitMaskImage:
      'linear-gradient(to right, rgba(0,0,0,0) 28%, rgba(0,0,0,0.72) 46%, rgba(0,0,0,1) 58%, rgba(0,0,0,1) 100%)',
    backgroundImage: `linear-gradient(132deg, rgba(255,255,255,0.24) 0%, rgba(${r},${g},${b},0.22) 34%, rgba(${r},${g},${b},0.32) 70%, rgba(255,255,255,0.14) 100%), linear-gradient(180deg, rgba(255,255,255,0.16) 0%, rgba(14,16,28,0.14) 55%, rgba(10,12,22,0.22) 100%)`,
  };

  const idleGlassStyle: CSSProperties = {
    backdropFilter: 'blur(26px) saturate(185%)',
    WebkitBackdropFilter: 'blur(26px) saturate(185%)',
    backgroundImage:
      'linear-gradient(138deg, rgba(255,255,255,0.20) 0%, rgba(255,255,255,0.08) 46%, rgba(14,18,32,0.22) 100%)',
  };

  const glassOverlaySvg = (
    <svg
      viewBox="0 0 330 158"
      className="pointer-events-none absolute inset-0 z-20 h-full w-full"
      aria-hidden="true"
    >
      <defs>
        <linearGradient id={rimGradId} x1="0%" y1="0%" x2="100%" y2="100%">
          <stop offset="0%" stopColor="#FFFFFF" stopOpacity="0.68" />
          <stop offset="28%" stopColor="#FFFFFF" stopOpacity="0.22" />
          <stop offset="52%" stopColor="#FFFFFF" stopOpacity="0.08" />
          <stop offset="78%" stopColor="#FFFFFF" stopOpacity="0.26" />
          <stop offset="100%" stopColor="#FFFFFF" stopOpacity="0.58" />
        </linearGradient>
        <linearGradient id={innerRimGradId} x1="50%" y1="0%" x2="50%" y2="100%">
          <stop offset="0%" stopColor="#FFFFFF" stopOpacity="0.30" />
          <stop offset="25%" stopColor="#FFFFFF" stopOpacity="0.06" />
          <stop offset="85%" stopColor="#FFFFFF" stopOpacity="0.04" />
          <stop offset="100%" stopColor="#FFFFFF" stopOpacity="0.20" />
        </linearGradient>
      </defs>

      {/* Outer & inner Apple Liquid Glass specular bevel rims */}
      <rect
        x="0.75"
        y="0.75"
        width="328.5"
        height="156.5"
        rx="25.25"
        fill="none"
        stroke={`url(#${rimGradId})`}
        strokeWidth="1.35"
      />
      <rect
        x="1.75"
        y="1.75"
        width="326.5"
        height="154.5"
        rx="24.25"
        fill="none"
        stroke={`url(#${innerRimGradId})`}
        strokeWidth="0.9"
      />
    </svg>
  );

  const hasArtwork = Boolean(hasMedia && media?.thumbnailDataUrl);

  return (
    <section
      aria-label={tr(locale, 'widgetLib.nowPlaying.title')}
      style={cardStyle}
      className="relative flex h-[158px] w-[330px] overflow-hidden rounded-[26px] text-white"
    >
      {hasMedia && media && hasArtwork ? (
        <>
          {/* Layer 1A: Crisp edge-to-edge left artwork smoothly feathered into glass */}
          <div
            className="pointer-events-none absolute inset-y-0 left-0 w-[56%]"
            style={{
              maskImage:
                'linear-gradient(to right, rgba(0,0,0,1) 0%, rgba(0,0,0,1) 50%, rgba(0,0,0,0.62) 72%, rgba(0,0,0,0) 100%)',
              WebkitMaskImage:
                'linear-gradient(to right, rgba(0,0,0,1) 0%, rgba(0,0,0,1) 50%, rgba(0,0,0,0.62) 72%, rgba(0,0,0,0) 100%)',
            }}
          >
            <img
              src={media.thumbnailDataUrl!}
              alt={media.title}
              draggable={false}
              className="h-full w-full object-cover"
            />
          </div>

          {/* Layer 1B: Subtle blurred artwork ambient bleed into right glass */}
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0"
            style={{
              maskImage:
                'linear-gradient(to right, rgba(0,0,0,0) 28%, rgba(0,0,0,0.85) 50%, rgba(0,0,0,0.36) 80%, rgba(0,0,0,0.16) 100%)',
              WebkitMaskImage:
                'linear-gradient(to right, rgba(0,0,0,0) 28%, rgba(0,0,0,0.85) 50%, rgba(0,0,0,0.36) 80%, rgba(0,0,0,0.16) 100%)',
            }}
          >
            <img
              src={media.thumbnailDataUrl!}
              alt=""
              draggable={false}
              className="h-full w-full scale-[1.18] object-cover opacity-[0.34]"
              style={{ filter: 'blur(26px) saturate(1.75) brightness(1.02)' }}
            />
          </div>

          {/* Layer 2: Right-side true translucent Liquid Glass pane */}
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0"
            style={rightGlassStyle}
          />

          {/* Layer 3: Liquid Glass specular bevel rims */}
          {glassOverlaySvg}

          {/* Layer 4: Right Track Details, Timeline & Pure White Controls */}
          <div className="relative z-10 ml-[126px] flex h-full min-w-0 flex-1 flex-col justify-between py-3.5 pr-4">
            <div className="min-w-0 pt-0.5">
              <div className="truncate text-[16px] leading-tight font-bold tracking-[-0.015em] text-white drop-shadow-[0_1px_6px_rgba(0,0,0,0.45)]">
                {media.title}
              </div>
              <div className="mt-0.5 truncate text-[12px] font-medium text-white/86 drop-shadow-[0_1px_4px_rgba(0,0,0,0.4)]">
                {media.artist || media.sourceApp}
              </div>
            </div>

            <div className="flex items-center gap-2 pt-1">
              <span className="w-[26px] shrink-0 text-[10px] font-semibold text-white/85 tabular-nums drop-shadow-[0_1px_4px_rgba(0,0,0,0.4)]">
                {duration > 1 ? formatMediaClock(livePos) : '0:00'}
              </span>
              <div className="h-[5px] flex-1 overflow-hidden rounded-full bg-white/28">
                <div
                  className="h-full rounded-full bg-white shadow-[0_0_8px_rgba(255,255,255,0.5)] transition-[width] duration-300"
                  style={{ width: `${progressPct}%` }}
                />
              </div>
              <span className="w-[30px] shrink-0 text-right text-[10px] font-semibold text-white/85 tabular-nums drop-shadow-[0_1px_4px_rgba(0,0,0,0.4)]">
                {duration > 1 ? `-${formatMediaClock(remaining)}` : '0:00'}
              </span>
            </div>

            <div className="flex items-center justify-center gap-5 pt-0.5">
              <button
                type="button"
                onClick={() => sertachUIBridge.mediaPrevious()}
                aria-label="Previous"
                className="flex h-7 w-7 items-center justify-center rounded-full text-white/95 drop-shadow-[0_1px_5px_rgba(0,0,0,0.42)] transition-all hover:scale-110 hover:bg-white/16 active:scale-95"
              >
                <FeatherRewindIcon />
              </button>
              <button
                type="button"
                onClick={() => sertachUIBridge.mediaPlayPause()}
                aria-label="Play/Pause"
                className="flex h-8 w-8 items-center justify-center rounded-full text-white drop-shadow-[0_1px_6px_rgba(0,0,0,0.45)] transition-all hover:scale-112 hover:bg-white/16 active:scale-95"
              >
                <FeatherPlayPauseIcon playing={isPlaying} />
              </button>
              <button
                type="button"
                onClick={() => sertachUIBridge.mediaNext()}
                aria-label="Next"
                className="flex h-7 w-7 items-center justify-center rounded-full text-white/95 drop-shadow-[0_1px_5px_rgba(0,0,0,0.42)] transition-all hover:scale-110 hover:bg-white/16 active:scale-95"
              >
                <FeatherForwardIcon />
              </button>
            </div>
          </div>
        </>
      ) : hasMedia && media ? (
        <>
          {/* Option A: Full-Width Pure Liquid Glass layout when site provides no real artwork */}
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0"
            style={{
              backdropFilter: 'blur(26px) saturate(190%) brightness(1.06)',
              WebkitBackdropFilter: 'blur(26px) saturate(190%) brightness(1.06)',
              backgroundImage:
                'linear-gradient(135deg, rgba(255,255,255,0.22) 0%, rgba(255,255,255,0.09) 48%, rgba(12,15,26,0.24) 100%)',
            }}
          />
          {glassOverlaySvg}

          <div className="relative z-10 flex h-full w-full flex-col justify-between px-5 py-3.5 text-center">
            <div className={`flex min-w-0 items-center pt-0.5 ${siteIconDataUrl ? 'justify-center gap-2.5' : 'justify-center'}`}>
              {siteIconDataUrl && (
                <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-[10px] border border-white/25 bg-white/12 shadow-[inset_0_1px_0_rgba(255,255,255,0.24),0_2px_8px_rgba(0,0,0,0.2)] backdrop-blur-md">
                  <img
                    src={siteIconDataUrl}
                    alt=""
                    draggable={false}
                    className="h-5 w-5 object-contain"
                  />
                </span>
              )}
              <div className={`min-w-0 ${siteIconDataUrl ? 'text-left' : 'text-center'}`}>
                <div className="truncate text-[15.5px] leading-tight font-bold tracking-[-0.015em] text-white drop-shadow-[0_1px_6px_rgba(0,0,0,0.45)]">
                  {media.title}
                </div>
                <div className="mt-1 truncate text-[11.5px] font-medium text-white/80 drop-shadow-[0_1px_4px_rgba(0,0,0,0.4)]">
                  {media.artist || media.sourceApp}
                </div>
              </div>
            </div>

            <div className="flex items-center gap-2.5 px-1">
              <span className="w-[28px] shrink-0 text-left text-[10px] font-semibold text-white/85 tabular-nums drop-shadow-[0_1px_4px_rgba(0,0,0,0.4)]">
                {duration > 1 ? formatMediaClock(livePos) : '0:00'}
              </span>
              <div className="h-[5px] flex-1 overflow-hidden rounded-full bg-white/28">
                <div
                  className="h-full rounded-full bg-white shadow-[0_0_8px_rgba(255,255,255,0.5)] transition-[width] duration-300"
                  style={{ width: `${progressPct}%` }}
                />
              </div>
              <span className="w-[32px] shrink-0 text-right text-[10px] font-semibold text-white/85 tabular-nums drop-shadow-[0_1px_4px_rgba(0,0,0,0.4)]">
                {duration > 1 ? `-${formatMediaClock(remaining)}` : '0:00'}
              </span>
            </div>

            <div className="flex items-center justify-center gap-6 pb-0.5">
              <button
                type="button"
                onClick={() => sertachUIBridge.mediaPrevious()}
                aria-label="Previous"
                className="flex h-7 w-7 items-center justify-center rounded-full text-white/95 drop-shadow-[0_1px_5px_rgba(0,0,0,0.42)] transition-all hover:scale-110 hover:bg-white/16 active:scale-95"
              >
                <FeatherRewindIcon />
              </button>
              <button
                type="button"
                onClick={() => sertachUIBridge.mediaPlayPause()}
                aria-label="Play/Pause"
                className="flex h-8 w-8 items-center justify-center rounded-full text-white drop-shadow-[0_1px_6px_rgba(0,0,0,0.45)] transition-all hover:scale-112 hover:bg-white/16 active:scale-95"
              >
                <FeatherPlayPauseIcon playing={isPlaying} />
              </button>
              <button
                type="button"
                onClick={() => sertachUIBridge.mediaNext()}
                aria-label="Next"
                className="flex h-7 w-7 items-center justify-center rounded-full text-white/95 drop-shadow-[0_1px_5px_rgba(0,0,0,0.42)] transition-all hover:scale-110 hover:bg-white/16 active:scale-95"
              >
                <FeatherForwardIcon />
              </button>
            </div>
          </div>
        </>
      ) : (
        <>
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0"
            style={idleGlassStyle}
          />
          {glassOverlaySvg}
          <div className="relative z-10 flex flex-1 flex-col items-center justify-center gap-2 text-center">
            <div className="flex h-11 w-11 items-center justify-center rounded-2xl border border-white/25 bg-white/14 text-white/85 backdrop-blur-md">
              <Music className="h-5 w-5" />
            </div>
            <div className="text-[12px] font-medium text-white/85 drop-shadow-[0_1px_4px_rgba(0,0,0,0.4)]">
              {tr(locale, 'widgets.nowPlayingEmpty')}
            </div>
          </div>
        </>
      )}
    </section>
  );
}

// 24. Matte Photo Frame Widget (158×158)
function IllustratedPhotoEmblem() {
  return (
    <svg viewBox="0 0 42 42" className="h-10 w-10" aria-hidden="true">
      <rect
        x="3"
        y="5"
        width="36"
        height="32"
        rx="8"
        fill="#1E2028"
        stroke="rgba(255,255,255,0.14)"
        strokeWidth="1.2"
      />
      <circle cx="13.5" cy="14" r="3" fill="#FF9F0A" />
      <path d="M7 31l8.5-9.5 6 6.2 4.5-4.5L35 31Z" fill="rgba(255,255,255,0.82)" />
    </svg>
  );
}

export function PhotoFrameWidget({
  photos,
  locale,
}: {
  photos: string[];
  locale?: UiLocaleBundle;
}) {
  const [index, setIndex] = useState(0);

  useEffect(() => {
    if (index >= photos.length && photos.length > 0) setIndex(0);
  }, [photos.length, index]);

  useEffect(() => {
    if (photos.length <= 1) return;
    const timer = window.setInterval(() => setIndex((i) => (i + 1) % photos.length), 12000);
    return () => window.clearInterval(timer);
  }, [photos.length]);

  const activeIdx = photos.length > 0 ? index % photos.length : 0;
  const currentUrl = photos.length > 0 ? photos[activeIdx] : null;
  const dotCount = Math.min(photos.length, 5);

  return (
    <section
      aria-label={tr(locale, 'widgets.photoAria')}
      style={MATTE_OBSIDIAN_STYLE}
      className="group relative flex h-[158px] w-[158px] flex-col items-center justify-center overflow-hidden rounded-[26px] text-white"
    >
      {currentUrl ? (
        <>
          <img
            src={currentUrl}
            alt={tr(locale, 'widgets.photoAria')}
            draggable={false}
            className="h-full w-full object-cover transition-transform duration-500 group-hover:scale-[1.03]"
          />
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0 rounded-[26px] shadow-[inset_0_0_0_1px_rgba(255,255,255,0.14)]"
          />
          <div className="pointer-events-none absolute inset-x-0 bottom-0 h-14 bg-gradient-to-t from-black/75 via-black/30 to-transparent" />

          {photos.length > 1 && (
            <div className="pointer-events-none absolute bottom-2.5 left-1/2 flex -translate-x-1/2 items-center gap-1 transition-opacity duration-150 group-hover:opacity-0">
              {Array.from({ length: dotCount }, (_, i) => (
                <span
                  key={i}
                  className={`h-1 rounded-full transition-all ${
                    i === activeIdx % dotCount ? 'w-2.5 bg-white' : 'w-1 bg-white/45'
                  }`}
                />
              ))}
            </div>
          )}

          <div className="absolute inset-x-2 bottom-2 flex items-center justify-between gap-1 opacity-0 transition-opacity duration-150 group-hover:opacity-100">
            {photos.length > 1 ? (
              <div className="flex items-center gap-1">
                <button
                  type="button"
                  onClick={() => setIndex((i) => (i - 1 + photos.length) % photos.length)}
                  aria-label={tr(locale, 'widgets.photoPrev')}
                  className="flex h-6 w-6 items-center justify-center rounded-full bg-[#16171C] text-white ring-1 ring-white/15 hover:bg-[#252730]"
                >
                  <ChevronLeft className="h-3.5 w-3.5" />
                </button>
                <button
                  type="button"
                  onClick={() => setIndex((i) => (i + 1) % photos.length)}
                  aria-label={tr(locale, 'widgets.photoNext')}
                  className="flex h-6 w-6 items-center justify-center rounded-full bg-[#16171C] text-white ring-1 ring-white/15 hover:bg-[#252730]"
                >
                  <ChevronRight className="h-3.5 w-3.5" />
                </button>
              </div>
            ) : (
              <span />
            )}

            <div className="flex items-center gap-1">
              <button
                type="button"
                onClick={() => sertachUIBridge.widgetPickPhoto()}
                title={tr(locale, 'widgets.photoPickBtn')}
                aria-label={tr(locale, 'widgets.photoPickBtn')}
                className="flex h-6 w-6 items-center justify-center rounded-full bg-[#16171C] text-white ring-1 ring-white/15 hover:bg-[#252730]"
              >
                <ImageIcon className="h-3 w-3" />
              </button>
              <button
                type="button"
                onClick={() => sertachUIBridge.widgetPickPhotoFolder()}
                title={tr(locale, 'widgets.photoFolderBtn')}
                aria-label={tr(locale, 'widgets.photoFolderBtn')}
                className="flex h-6 w-6 items-center justify-center rounded-full bg-[#16171C] text-white ring-1 ring-white/15 hover:bg-[#252730]"
              >
                <FolderOpen className="h-3 w-3" />
              </button>
              <button
                type="button"
                onClick={() => sertachUIBridge.widgetClearPhotos()}
                title={tr(locale, 'widgets.photoClearBtn')}
                aria-label={tr(locale, 'widgets.photoClearBtn')}
                className="flex h-6 w-6 items-center justify-center rounded-full bg-[#16171C] text-white/80 ring-1 ring-white/15 hover:bg-rose-500 hover:text-white"
              >
                <RotateCcw className="h-3 w-3" />
              </button>
            </div>
          </div>
        </>
      ) : (
        <div className="flex flex-col items-center gap-2.5 px-3 text-center">
          <IllustratedPhotoEmblem />
          <div className="text-[11px] leading-snug font-medium text-white/65">
            {tr(locale, 'widgets.photoEmpty')}
          </div>
          <div className="flex items-center gap-1.5">
            <button
              type="button"
              onClick={() => sertachUIBridge.widgetPickPhoto()}
              className="rounded-full bg-[#22252E] px-2.5 py-1 text-[10px] font-semibold text-white/92 ring-1 ring-white/10 hover:bg-[#2D313D]"
            >
              {tr(locale, 'widgets.photoPickBtn')}
            </button>
            <button
              type="button"
              onClick={() => sertachUIBridge.widgetPickPhotoFolder()}
              className="rounded-full bg-[#22252E] px-2.5 py-1 text-[10px] font-semibold text-white/92 ring-1 ring-white/10 hover:bg-[#2D313D]"
            >
              {tr(locale, 'widgets.photoFolderBtn')}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
