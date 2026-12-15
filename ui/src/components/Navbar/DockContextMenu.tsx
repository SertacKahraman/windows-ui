import { useEffect, useRef } from 'react';
import { motion } from 'framer-motion';
import { Eye, Minimize2, Pin, PinOff, Play, X } from 'lucide-react';
import type { DockApp } from '../../bridge/types';
import { harmonyBridge } from '../../bridge/harmonyBridge';

interface DockContextMenuProps {
  app: DockApp;
  anchorX: number;
  theme: 'dark' | 'light';
  onClose: () => void;
}

export function DockContextMenu({
  app,
  anchorX,
  theme,
  onClose,
}: DockContextMenuProps) {
  const menuRef = useRef<HTMLDivElement>(null);
  const isDark = theme === 'dark';

  useEffect(() => {
    const handlePointerDown = (event: MouseEvent) => {
      if (menuRef.current && !menuRef.current.contains(event.target as Node)) {
        onClose();
      }
    };
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onClose();
    };

    window.addEventListener('mousedown', handlePointerDown);
    window.addEventListener('keydown', handleKeyDown);
    return () => {
      window.removeEventListener('mousedown', handlePointerDown);
      window.removeEventListener('keydown', handleKeyDown);
    };
  }, [onClose]);

  const itemClass = isDark
    ? 'hover:bg-white/10 text-white/90'
    : 'hover:bg-slate-900/8 text-slate-800';

  const safeLeft =
    typeof window !== 'undefined'
      ? Math.max(116, Math.min(window.innerWidth - 116, anchorX))
      : anchorX;

  return (
    <motion.div
      ref={menuRef}
      role="menu"
      aria-label={`${app.name} seçenekleri`}
      initial={{ opacity: 0, y: 8, scale: 0.95 }}
      animate={{ opacity: 1, y: 0, scale: 1 }}
      exit={{ opacity: 0, y: 6, scale: 0.96 }}
      transition={{ type: 'spring', stiffness: 480, damping: 32 }}
      style={{ left: safeLeft }}
      className={`fixed bottom-[58px] z-50 w-52 -translate-x-1/2 rounded-2xl p-1.5 text-[12.5px] ${
        isDark ? 'harmony-popover-dark' : 'harmony-popover-light'
      }`}
    >
      <div
        className={`mb-1 flex items-center justify-between px-2.5 py-1.5 text-[11px] font-medium ${
          isDark ? 'text-white/55' : 'text-slate-500'
        }`}
      >
        <span className="truncate">{app.name}</span>
        {app.running && (
          <span className="rounded-full bg-emerald-400/15 px-1.5 py-0.5 text-[10px] text-emerald-400">
            Açık
          </span>
        )}
      </div>

      <button
        type="button"
        role="menuitem"
        onClick={() => {
          harmonyBridge.activateApp(app.id);
          onClose();
        }}
        className={`flex w-full items-center gap-2.5 rounded-xl px-2.5 py-2 text-left transition-colors ${itemClass}`}
      >
        {!app.running ? (
          <Play className="h-3.5 w-3.5 opacity-80" aria-hidden="true" />
        ) : app.focused && !app.minimized ? (
          <Minimize2 className="h-3.5 w-3.5 opacity-80" aria-hidden="true" />
        ) : (
          <Eye className="h-3.5 w-3.5 opacity-80" aria-hidden="true" />
        )}
        <span>
          {!app.running
            ? 'Uygulamayı Başlat'
            : app.focused && !app.minimized
              ? 'Pencereyi Küçült'
              : 'Öne Getir'}
        </span>
      </button>

      <button
        type="button"
        role="menuitem"
        onClick={() => {
          harmonyBridge.togglePin(app.id);
          onClose();
        }}
        className={`flex w-full items-center gap-2.5 rounded-xl px-2.5 py-2 text-left transition-colors ${itemClass}`}
      >
        {app.pinned ? (
          <PinOff className="h-3.5 w-3.5 opacity-80" aria-hidden="true" />
        ) : (
          <Pin className="h-3.5 w-3.5 opacity-80" aria-hidden="true" />
        )}
        <span>{app.pinned ? 'Sabitlemeyi Kaldır' : "Dock'a Sabitle"}</span>
      </button>

      {app.running && (
        <>
          <div
            className={`my-1 h-px ${
              isDark ? 'bg-white/10' : 'bg-slate-900/10'
            }`}
          />
          <button
            type="button"
            role="menuitem"
            onClick={() => {
              harmonyBridge.closeApp(app.id);
              onClose();
            }}
            className="flex w-full items-center gap-2.5 rounded-xl px-2.5 py-2 text-left text-rose-400 transition-colors hover:bg-rose-500/15"
          >
            <X className="h-3.5 w-3.5" aria-hidden="true" />
            <span>Pencereyi Kapat</span>
          </button>
        </>
      )}
    </motion.div>
  );
}
