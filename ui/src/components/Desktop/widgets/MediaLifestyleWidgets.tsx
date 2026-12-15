import { useEffect, useState, type CSSProperties } from 'react';
import {
  ChevronLeft,
  ChevronRight,
  FolderOpen,
  Image as ImageIcon,
  Music,
  RotateCcw,
} from 'lucide-react';
import { harmonyBridge } from '../../../bridge/harmonyBridge';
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

// 23. BetterMacWidgets-Style Feathered Artwork Now Playing Card (330×158)
export function NowPlayingWidget({
  media,
  locale,
}: {
  media?: MediaSessionInfo;
  locale?: UiLocaleBundle;
}) {
  const hasMedia = Boolean(media?.hasMedia);
  const accent = media?.accentHex || '#5B3FD9';
  const syncedPos = media?.positionSeconds ?? 0;
  const duration = media?.durationSeconds ?? 0;
  const isPlaying = Boolean(media?.isPlaying);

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

  const cardStyle: CSSProperties = hasMedia
    ? {
        backgroundColor: '#2B2158',
        backgroundImage: `radial-gradient(circle at 86% 24%, ${accent}C4 0%, rgba(28,22,58,0.92) 72%, #171429 100%)`,
        boxShadow:
          'inset 0 1px 0 rgba(255,255,255,0.28), inset 0 0 0 1px rgba(255,255,255,0.16), 0 18px 36px rgba(0,0,0,0.44)',
      }
    : {
        backgroundColor: '#1E1A36',
        backgroundImage: 'linear-gradient(145deg, #2D255C 0%, #171429 100%)',
        boxShadow:
          'inset 0 1px 0 rgba(255,255,255,0.16), inset 0 0 0 1px rgba(255,255,255,0.1), 0 18px 36px rgba(0,0,0,0.42)',
      };

  return (
    <section
      aria-label={tr(locale, 'widgetLib.nowPlaying.title')}
      style={cardStyle}
      className="relative flex h-[158px] w-[330px] overflow-hidden rounded-[26px] text-white"
    >
      {/* Subtle decorative sweeping wave layer matching reference */}
      <svg
        viewBox="0 0 330 158"
        className="pointer-events-none absolute inset-0 h-full w-full"
        aria-hidden="true"
      >
        <path
          d="M140,0 C192,28 175,92 246,120 C285,135 312,134 330,126 L330,158 L120,158 Z"
          fill={accent}
          opacity="0.22"
        />
        <path
          d="M172,0 C215,38 242,72 330,78 L330,0 Z"
          fill="#FFFFFF"
          opacity="0.06"
        />
      </svg>

      {hasMedia && media ? (
        <>
          {/* Left full-height edge-to-edge album artwork feathered into card backdrop */}
          <div
            className="pointer-events-none absolute inset-y-0 left-0 w-[56%]"
            style={{
              maskImage: 'linear-gradient(to right, rgba(0,0,0,1) 42%, rgba(0,0,0,0) 98%)',
              WebkitMaskImage:
                'linear-gradient(to right, rgba(0,0,0,1) 42%, rgba(0,0,0,0) 98%)',
            }}
          >
            {media.thumbnailDataUrl ? (
              <img
                src={media.thumbnailDataUrl}
                alt={media.title}
                draggable={false}
                className="h-full w-full object-cover"
              />
            ) : (
              <div
                className="flex h-full w-full items-center justify-center"
                style={{
                  backgroundImage: `linear-gradient(155deg, ${accent}AA 0%, #181430 100%)`,
                }}
              >
                <Music className="h-10 w-10 text-white/45" />
              </div>
            )}
          </div>

          {/* Subtle dark scrim under right text on very bright artwork */}
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-y-0 right-0 w-[64%] bg-gradient-to-l from-black/32 via-black/14 to-transparent"
          />

          {/* Top-left Source App Pill */}
          {media.sourceApp && (
            <span className="pointer-events-none absolute top-2.5 left-3 z-20 rounded-full bg-black/52 px-2 py-0.5 text-[9px] font-bold tracking-[0.06em] text-white/95 uppercase backdrop-blur-xs">
              {media.sourceApp}
            </span>
          )}

          {/* Bottom-left Live EQ Pill */}
          <div
            aria-hidden="true"
            className="pointer-events-none absolute bottom-2.5 left-3 z-20 flex h-[22px] items-center gap-[3px] rounded-full bg-black/54 px-2.5 backdrop-blur-xs"
          >
            {[0, 140, 280, 90].map((delayMs, i) => (
              <span
                key={i}
                style={
                  isPlaying
                    ? { animationDelay: `${delayMs}ms`, height: i % 2 === 0 ? '10px' : '12px' }
                    : { transform: 'scaleY(0.35)', height: '10px' }
                }
                className={`w-[2.2px] rounded-full bg-white ${
                  isPlaying ? 'media-eq-bar' : 'opacity-70'
                }`}
              />
            ))}
          </div>

          {/* Right Track Details + Timeline + Pure White Controls */}
          <div className="relative z-10 ml-[122px] flex h-full min-w-0 flex-1 flex-col justify-between py-4 pr-4">
            <div className="min-w-0 pt-0.5">
              <div className="truncate text-[16px] leading-tight font-bold tracking-[-0.015em] text-white drop-shadow-xs">
                {media.title}
              </div>
              <div className="mt-0.5 truncate text-[12px] font-medium text-white/82">
                {media.artist || media.sourceApp}
              </div>
            </div>

            <div className="flex items-center gap-2 pt-1">
              <span className="w-[26px] shrink-0 text-[10px] font-semibold text-white/80 tabular-nums">
                {duration > 1 ? formatMediaClock(livePos) : '0:00'}
              </span>
              <div className="h-[4.5px] flex-1 overflow-hidden rounded-full bg-white/28">
                <div
                  className="h-full rounded-full bg-white transition-[width] duration-300"
                  style={{ width: `${progressPct}%` }}
                />
              </div>
              <span className="w-[30px] shrink-0 text-right text-[10px] font-semibold text-white/80 tabular-nums">
                {duration > 1 ? `-${formatMediaClock(remaining)}` : '0:00'}
              </span>
            </div>

            <div className="flex items-center justify-center gap-6 pt-0.5">
              <button
                type="button"
                onClick={() => harmonyBridge.mediaPrevious()}
                aria-label="Previous"
                className="flex h-7 w-7 items-center justify-center rounded-full text-white/92 transition-transform hover:scale-110 active:scale-95"
              >
                <FeatherRewindIcon />
              </button>
              <button
                type="button"
                onClick={() => harmonyBridge.mediaPlayPause()}
                aria-label="Play/Pause"
                className="flex h-8 w-8 items-center justify-center rounded-full text-white transition-transform hover:scale-112 active:scale-95"
              >
                <FeatherPlayPauseIcon playing={isPlaying} />
              </button>
              <button
                type="button"
                onClick={() => harmonyBridge.mediaNext()}
                aria-label="Next"
                className="flex h-7 w-7 items-center justify-center rounded-full text-white/92 transition-transform hover:scale-110 active:scale-95"
              >
                <FeatherForwardIcon />
              </button>
            </div>
          </div>
        </>
      ) : (
        <div className="relative z-10 flex flex-1 flex-col items-center justify-center gap-2 text-center">
          <div className="flex h-11 w-11 items-center justify-center rounded-2xl bg-white/10 text-white/75 ring-1 ring-white/15">
            <Music className="h-5 w-5" />
          </div>
          <div className="text-[12px] font-medium text-white/70">
            {tr(locale, 'widgets.nowPlayingEmpty')}
          </div>
        </div>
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
                onClick={() => harmonyBridge.widgetPickPhoto()}
                title={tr(locale, 'widgets.photoPickBtn')}
                aria-label={tr(locale, 'widgets.photoPickBtn')}
                className="flex h-6 w-6 items-center justify-center rounded-full bg-[#16171C] text-white ring-1 ring-white/15 hover:bg-[#252730]"
              >
                <ImageIcon className="h-3 w-3" />
              </button>
              <button
                type="button"
                onClick={() => harmonyBridge.widgetPickPhotoFolder()}
                title={tr(locale, 'widgets.photoFolderBtn')}
                aria-label={tr(locale, 'widgets.photoFolderBtn')}
                className="flex h-6 w-6 items-center justify-center rounded-full bg-[#16171C] text-white ring-1 ring-white/15 hover:bg-[#252730]"
              >
                <FolderOpen className="h-3 w-3" />
              </button>
              <button
                type="button"
                onClick={() => harmonyBridge.widgetClearPhotos()}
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
              onClick={() => harmonyBridge.widgetPickPhoto()}
              className="rounded-full bg-[#22252E] px-2.5 py-1 text-[10px] font-semibold text-white/92 ring-1 ring-white/10 hover:bg-[#2D313D]"
            >
              {tr(locale, 'widgets.photoPickBtn')}
            </button>
            <button
              type="button"
              onClick={() => harmonyBridge.widgetPickPhotoFolder()}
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
