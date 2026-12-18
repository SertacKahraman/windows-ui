import { motion } from 'framer-motion';
import { Search } from 'lucide-react';
import { sertachUIBridge } from '../../bridge/sertachUIBridge';

interface LeftZoneProps {
  theme: 'dark' | 'light';
  floatingContrast?: boolean;
}

export function LeftZone({ theme, floatingContrast = false }: LeftZoneProps) {
  const isDark = theme === 'dark';

  return (
    <div
      className={`flex items-center gap-1.5 pl-3 whitespace-nowrap transition-[color,filter] duration-300 ${
        floatingContrast
          ? isDark
            ? 'sertachui-float-fg-dark'
            : 'sertachui-float-fg-light'
          : ''
      }`}
    >
      {/* Sertach UI logo opens the Start menu */}
      <motion.button
        type="button"
        aria-label="Sertach UI Başlat"
        title="Başlat (Win)"
        onClick={() => sertachUIBridge.triggerAction('start')}
        whileHover={{ scale: 1.07 }}
        whileTap={{ scale: 0.91 }}
        transition={{ type: 'spring', stiffness: 460, damping: 28 }}
        className={`group relative flex h-9 w-9 items-center justify-center rounded-full transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 ${
          isDark ? 'hover:bg-white/10' : 'hover:bg-slate-900/8'
        }`}
      >
        <span
          aria-hidden="true"
          className={`pointer-events-none absolute inset-1.5 rounded-full opacity-0 blur-[5px] transition-opacity duration-200 group-hover:opacity-70 ${
            isDark ? 'bg-sky-300/35' : 'bg-sky-500/25'
          }`}
        />
        <img
          src={isDark ? '/sertach-ui-logo-white.png' : '/sertach-ui-logo-black.png'}
          alt=""
          aria-hidden="true"
          draggable={false}
          className="relative h-6 w-6 object-contain"
        />
      </motion.button>

      {/* Minimal borderless Sertach UI Search button */}
      <motion.button
        type="button"
        aria-label="Ara"
        title="Uygulama ve dosya ara (Alt+Space)"
        onClick={() => sertachUIBridge.triggerAction('search')}
        whileTap={{ scale: 0.96 }}
        transition={{ type: 'spring', stiffness: 500, damping: 32 }}
        className={`flex h-8 items-center gap-2 rounded-full px-3 text-[13px] font-normal tracking-[-0.01em] transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/70 ${
          isDark
            ? 'text-white/82 hover:bg-white/10 hover:text-white'
            : 'text-slate-800/85 hover:bg-slate-900/8 hover:text-slate-950'
        }`}
      >
        <Search className="h-[14px] w-[14px] stroke-[2]" aria-hidden="true" />
        <span>Ara</span>
      </motion.button>
    </div>
  );
}
