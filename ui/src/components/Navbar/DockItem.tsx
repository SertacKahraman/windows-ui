import type { MouseEvent, PointerEvent } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import type { AppGlyphId, IconStyleMode } from '../../bridge/types';
import { sertachUIBridge } from '../../bridge/sertachUIBridge';
import { AppGlyph } from '../SertachUIIcons/AppGlyph';

interface DockItemProps {
  appId?: string;
  label: string;
  windowTitle?: string;
  windowCount?: number;
  glyphId: AppGlyphId | 'app-drawer' | 'windows-search';
  iconDataUrl?: string;
  iconAccentHex?: string;
  iconFullBleed?: boolean;
  iconLightMono?: boolean;
  iconStyle?: IconStyleMode;
  isNativeHost?: boolean;
  inverted?: boolean;
  magnification?: boolean;
  dayOfMonth?: number;
  running?: boolean;
  focused?: boolean;
  minimized?: boolean;
  badgeCount?: number;
  theme: 'dark' | 'light';
  distanceFromHover: number | null;
  isHovered: boolean;
  isDragging?: boolean;
  dragOffsetX?: number;
  shiftX?: number;
  suppressTooltip?: boolean;
  onHoverStart: () => void;
  onHoverEnd: () => void;
  onClick: () => void;
  onContextMenu?: (event: MouseEvent<HTMLButtonElement>) => void;
  onPointerDown?: (event: PointerEvent<HTMLButtonElement>) => void;
  onPointerMove?: (event: PointerEvent<HTMLButtonElement>) => void;
  onPointerUp?: (event: PointerEvent<HTMLButtonElement>) => void;
  onPointerCancel?: (event: PointerEvent<HTMLButtonElement>) => void;
  onLostPointerCapture?: (event: PointerEvent<HTMLButtonElement>) => void;
}

export function DockItem({
  appId,
  label,
  windowTitle,
  windowCount = 0,
  glyphId,
  iconDataUrl,
  iconAccentHex,
  iconFullBleed,
  iconLightMono,
  iconStyle = 'original',
  isNativeHost = false,
  inverted = false,
  magnification = true,
  dayOfMonth,
  running = false,
  focused = false,
  minimized = false,
  badgeCount,
  theme,
  distanceFromHover,
  isHovered,
  isDragging = false,
  dragOffsetX = 0,
  shiftX = 0,
  suppressTooltip = false,
  onHoverStart,
  onHoverEnd,
  onClick,
  onContextMenu,
  onPointerDown,
  onPointerMove,
  onPointerUp,
  onPointerCancel,
  onLostPointerCapture,
}: DockItemProps) {
  const isDark = theme === 'dark';
  const isWindowsStart = glyphId === 'app-drawer';
  const isWindowsSearch = glyphId === 'windows-search';
  const showSquircleFrame =
    !isWindowsStart &&
    !isWindowsSearch &&
    (!iconDataUrl || iconStyle !== 'original');

  // Refined Sertach UI PC spring magnification sized cleanly for 38px squircles
  const scale = isDragging
    ? 1.12
    : !magnification || suppressTooltip
      ? 1
      : distanceFromHover === 0
        ? 1.11
        : distanceFromHover === 1
          ? 1.04
          : 1;
  const liftDir = inverted ? 1 : -1;
  const liftY = isDragging
    ? 4 * liftDir
    : !magnification || suppressTooltip
      ? 0
      : distanceFromHover === 0
        ? 2.5 * liftDir
        : distanceFromHover === 1
          ? 1 * liftDir
          : 0;

  const handleMouseEnter = (event: MouseEvent<HTMLButtonElement>) => {
    if (suppressTooltip || isDragging) return;
    onHoverStart();
    if (isNativeHost) {
      const rect = event.currentTarget.getBoundingClientRect();
      const status = running
        ? focused
          ? 'focused'
          : minimized
            ? 'minimized'
            : 'running'
        : null;
      sertachUIBridge.showNativeTooltip(
        windowTitle || label,
        status,
        rect.left + rect.width / 2,
        false,
        appId
      );
    }
  };

  const handleMouseLeave = () => {
    if (isDragging) return;
    onHoverEnd();
    if (isNativeHost) {
      sertachUIBridge.hideNativeTooltip();
    }
  };

  return (
    <div
      style={{
        transform: isDragging
          ? `translate3d(${dragOffsetX}px, 0, 0)`
          : shiftX !== 0
            ? `translate3d(${shiftX}px, 0, 0)`
            : undefined,
      }}
      className={`relative flex items-center justify-center ${
        inverted ? 'flex-col-reverse' : 'flex-col'
      } ${
        isDragging
          ? 'z-30'
          : 'transition-transform duration-150 ease-out'
      }`}
    >
      {/* Hover floating Sertach UI label & live window title pill (browser preview mode) */}
      <AnimatePresence>
        {!isNativeHost && isHovered && !suppressTooltip && !isDragging && (
          <motion.div
            initial={{ opacity: 0, y: 6, scale: 0.94 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: 4, scale: 0.96 }}
            transition={{ type: 'spring', stiffness: 520, damping: 34 }}
            className={`pointer-events-none absolute -top-11 z-40 flex max-w-[220px] items-center gap-1.5 whitespace-nowrap rounded-xl px-2.5 py-1 text-[11.5px] font-medium ${
              isDark ? 'sertachui-popover-dark' : 'sertachui-popover-light'
            }`}
          >
            <span className="truncate">{windowTitle || label}</span>
          </motion.div>
        )}
      </AnimatePresence>

      <motion.button
        type="button"
        aria-label={windowTitle ? `${label} — ${windowTitle}` : label}
        aria-pressed={focused}
        onMouseEnter={handleMouseEnter}
        onMouseLeave={handleMouseLeave}
        onFocus={onHoverStart}
        onBlur={onHoverEnd}
        onClick={onClick}
        onContextMenu={onContextMenu}
        onPointerDown={onPointerDown}
        onPointerMove={onPointerMove}
        onPointerUp={onPointerUp}
        onPointerCancel={onPointerCancel}
        onLostPointerCapture={onLostPointerCapture}
        animate={{ scale, y: liftY }}
        whileTap={isDragging ? undefined : { scale: 0.92, y: 0 }}
        transition={{ type: 'spring', stiffness: 460, damping: 28, mass: 0.7 }}
        className={`group relative flex h-[40px] w-[40px] touch-none items-center justify-center rounded-[11px] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/80 focus-visible:ring-offset-1 focus-visible:ring-offset-transparent ${
          isDragging ? 'cursor-grabbing' : ''
        }`}
      >
        {/* Optical glow only for tiled styles; pure frameless mode has ZERO background box */}
        {showSquircleFrame && (
          <span
            aria-hidden="true"
            className={`pointer-events-none absolute -inset-1 rounded-[14px] transition-opacity duration-200 ${
              isHovered
                ? isDark
                  ? 'bg-white/12 opacity-100 blur-[6px]'
                  : 'bg-slate-900/10 opacity-100 blur-[6px]'
                : focused
                  ? isDark
                    ? 'bg-white/8 opacity-80 blur-[5px]'
                    : 'bg-sky-500/12 opacity-80 blur-[5px]'
                  : 'opacity-0'
            }`}
          />
        )}

        {/* Squircle or pure frameless icon container (no clipping on frameless shadows) */}
        <span
          className={`relative ${isWindowsSearch ? 'flex items-center justify-center' : 'block'} h-[38px] w-[38px] ${
            showSquircleFrame ? 'sertachui-squircle overflow-hidden' : 'overflow-visible'
          }`}
        >
          {isWindowsSearch ? (
            <span
              className={`flex h-[30px] w-[30px] items-center justify-center text-[30px] leading-none ${
                isDark ? 'text-white/90' : 'text-slate-800/90'
              }`}
              style={{ fontFamily: '"Segoe Fluent Icons"' }}
              aria-hidden="true"
            >
              {'\uE721'}
            </span>
          ) : (
            <AppGlyph
              glyphId={glyphId}
              dayOfMonth={dayOfMonth}
              iconDataUrl={iconDataUrl}
              iconAccentHex={iconAccentHex}
              iconFullBleed={iconFullBleed}
              iconLightMono={iconLightMono}
              iconStyle={iconStyle}
              alt={label}
            />
          )}
          {/* Specular optical sheen on hover */}
          {showSquircleFrame && (
            <span
              aria-hidden="true"
              className="pointer-events-none absolute inset-0 bg-gradient-to-b from-white/30 via-transparent to-transparent opacity-0 transition-opacity duration-150 group-hover:opacity-100"
            />
          )}
        </span>

        {/* Notification count badge */}
        {badgeCount && badgeCount > 0 && (
          <span className="pointer-events-none absolute -top-0.5 -right-0.5 flex h-4 min-w-4 items-center justify-center rounded-full bg-rose-500 px-1 text-[9.5px] font-semibold text-white shadow-sm ring-1 ring-black/25">
            {badgeCount}
          </span>
        )}
      </motion.button>

      {/* Running-window dots; the foreground window gets the active pill. */}
      <div
        className={`${
          inverted ? 'mb-[2.5px]' : 'mt-[2.5px]'
        } flex h-[4px] items-center justify-center gap-[2.5px]`}
        aria-hidden="true"
      >
        {running &&
          (() => {
            const count = Math.max(1, Math.min(windowCount || 1, 4));
            return Array.from({ length: count }).map((_, idx) => (
              <motion.span
                key={idx}
                layout
                initial={{ opacity: 0, scaleX: 0.3 }}
                animate={{
                  opacity: focused && idx === 0 ? 1 : minimized ? 0.45 : 0.72,
                  width: focused && idx === 0 ? 22 : 4,
                }}
                transition={{ type: 'spring', stiffness: 480, damping: 32 }}
                className={`h-[3px] rounded-full ${
                  isDark
                    ? focused && idx === 0
                      ? 'bg-white shadow-[0_0_6px_rgba(255,255,255,0.75)]'
                      : 'bg-white'
                    : focused && idx === 0
                      ? 'bg-sky-600'
                      : 'bg-slate-600'
                }`}
              />
            ));
          })()}
      </div>
    </div>
  );
}
