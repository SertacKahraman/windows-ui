import type { MouseEvent, PointerEvent } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import type { AppGlyphId, IconStyleMode } from '../../bridge/types';
import { harmonyBridge } from '../../bridge/harmonyBridge';
import { AppGlyph } from '../HarmonyIcons/AppGlyph';

interface DockItemProps {
  appId?: string;
  label: string;
  windowTitle?: string;
  windowCount?: number;
  glyphId: AppGlyphId | 'app-drawer';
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
  const showSquircleFrame = !isWindowsStart && (!iconDataUrl || iconStyle !== 'original');

  // Refined HarmonyOS PC spring magnification sized cleanly for 38px squircles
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
      harmonyBridge.showNativeTooltip(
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
      harmonyBridge.hideNativeTooltip();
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
      {/* Hover floating HarmonyOS label & live window title pill (browser preview mode) */}
      <AnimatePresence>
        {!isNativeHost && isHovered && !suppressTooltip && !isDragging && (
          <motion.div
            initial={{ opacity: 0, y: 6, scale: 0.94 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: 4, scale: 0.96 }}
            transition={{ type: 'spring', stiffness: 520, damping: 34 }}
            className={`pointer-events-none absolute -top-11 z-40 flex max-w-[220px] items-center gap-1.5 whitespace-nowrap rounded-xl px-2.5 py-1 text-[11.5px] font-medium ${
              isDark ? 'harmony-popover-dark' : 'harmony-popover-light'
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
          className={`relative block h-[38px] w-[38px] ${
            showSquircleFrame ? 'harmony-squircle overflow-hidden' : 'overflow-visible'
          }`}
        >
          <AppGlyph
            glyphId={glyphId}
            dayOfMonth={dayOfMonth}
            iconDataUrl={iconDataUrl}
            iconAccentHex={iconAccentHex}
            iconFullBleed={iconFullBleed}
            iconLightMono={iconLightMono}
            iconStyle={iconStyle}
            theme={theme}
            alt={label}
          />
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

      {/* Running / Multi-window indicator pips along outer edge of dock (below when bottom dock, above when top dock) */}
      <div
        className={`${
          inverted ? 'mb-[2.5px]' : 'mt-[2.5px]'
        } flex h-[4px] items-center justify-center gap-[2.5px]`}
      >
        {running &&
          (() => {
            const count = Math.max(1, Math.min(windowCount || 1, 4));
            const pipWidth =
              count === 1
                ? focused
                  ? 14
                  : 6
                : count === 2
                  ? focused
                    ? 8
                    : 5.5
                  : count === 3
                    ? focused
                      ? 5.5
                      : 4.5
                    : 4;
            return Array.from({ length: count }).map((_, idx) => (
              <motion.span
                key={idx}
                layout
                initial={{ opacity: 0, scaleX: 0.3 }}
                animate={{
                  opacity: focused ? 1 : minimized ? 0.45 : 0.85,
                  width: pipWidth,
                }}
                transition={{ type: 'spring', stiffness: 480, damping: 32 }}
                className={`h-[3px] rounded-full ${
                  isDark
                    ? focused
                      ? 'bg-white shadow-[0_0_6px_rgba(255,255,255,0.75)]'
                      : 'bg-white/82'
                    : focused
                      ? 'bg-sky-600'
                      : 'bg-slate-600/80'
                }`}
              />
            ));
          })()}
      </div>
    </div>
  );
}
