import { useEffect, useState } from 'react';
import { AnimatePresence, motion } from 'framer-motion';
import { Eye, EyeOff, Layers, Moon, Plus, Sun } from 'lucide-react';
import { sertachUIBridge } from '../../bridge/sertachUIBridge';
import type { SertachUIState } from '../../bridge/types';

export type BackdropMode = 'cosmic' | 'daylight' | 'transparent';

interface DesktopStageProps {
  shell: SertachUIState;
  backdrop: BackdropMode;
  navbarTheme: 'dark' | 'light';
  fullscreenHidden: boolean;
  onBackdropChange: (mode: BackdropMode) => void;
  onThemeChange: (theme: 'dark' | 'light') => void;
  onToggleFullscreenHide: () => void;
}

export function DesktopStage({
  shell,
  backdrop,
  navbarTheme,
  fullscreenHidden,
  onBackdropChange,
  onThemeChange,
  onToggleFullscreenHide,
}: DesktopStageProps) {
  const [visibleFeedbackId, setVisibleFeedbackId] = useState<number | null>(null);

  useEffect(() => {
    if (!shell.lastFeedback) return;
    setVisibleFeedbackId(shell.lastFeedback.id);
    const timer = window.setTimeout(() => {
      setVisibleFeedbackId((cur) =>
        cur === shell.lastFeedback?.id ? null : cur
      );
    }, 2600);
    return () => window.clearTimeout(timer);
  }, [shell.lastFeedback]);

  const focusedApp = shell.apps.find((a) => a.focused && a.running && !a.minimized);
  const isLightBackdrop = backdrop === 'daylight';

  return (
    <div
      className={`relative h-full w-full overflow-hidden ${
        backdrop === 'transparent' ? 'transparency-grid' : ''
      }`}
    >
      {/* Sertach UI PC Cosmic Planet Backdrop (inspired by the uploaded photo) */}
      {backdrop === 'cosmic' && (
        <div
          aria-hidden="true"
          className="pointer-events-none absolute inset-0 bg-[#05070E]"
        >
          {/* Subtle upper starlight atmosphere */}
          <div
            className="absolute inset-0 opacity-90"
            style={{
              background:
                'radial-gradient(ellipse 80% 55% at 50% 0%, rgba(26, 48, 92, 0.28) 0%, transparent 70%)',
            }}
          />
          {/* Illuminated curved planet silhouette rising behind the bottom navbar */}
          <div
            className="absolute -bottom-[64vh] left-1/2 h-[112vh] w-[140vw] -translate-x-1/2 rounded-[50%]"
            style={{
              background:
                'radial-gradient(ellipse 68% 52% at 46% 18%, #1D4E9E 0%, #0D224A 38%, #071022 70%, #04070F 100%)',
              boxShadow:
                '0 -4px 42px rgba(76, 152, 255, 0.36), 0 -1px 2px rgba(190, 222, 255, 0.55), inset 0 18px 65px rgba(125, 190, 255, 0.28)',
            }}
          />
          {/* Fine organic starlight grain over the planet surface */}
          <svg
            className="absolute inset-0 h-full w-full opacity-55"
            xmlns="http://www.w3.org/2000/svg"
          >
            <g fill="#E2EEFF">
              <circle cx="14%" cy="18%" r="0.9" opacity="0.55" />
              <circle cx="29%" cy="11%" r="1.1" opacity="0.4" />
              <circle cx="44%" cy="22%" r="0.8" opacity="0.5" />
              <circle cx="62%" cy="14%" r="1.2" opacity="0.45" />
              <circle cx="79%" cy="24%" r="0.9" opacity="0.55" />
              <circle cx="88%" cy="10%" r="1" opacity="0.35" />
              <circle cx="22%" cy="62%" r="1.1" opacity="0.6" />
              <circle cx="31%" cy="74%" r="0.9" opacity="0.55" />
              <circle cx="38%" cy="68%" r="1.3" opacity="0.7" />
              <circle cx="49%" cy="80%" r="1" opacity="0.65" />
              <circle cx="57%" cy="71%" r="1.2" opacity="0.5" />
              <circle cx="67%" cy="84%" r="0.9" opacity="0.6" />
              <circle cx="74%" cy="76%" r="1.1" opacity="0.45" />
              <circle cx="19%" cy="83%" r="0.8" opacity="0.5" />
              <circle cx="42%" cy="89%" r="1" opacity="0.6" />
            </g>
          </svg>
        </div>
      )}

      {/* Clean Sertach UI Daylight Silk Backdrop */}
      {backdrop === 'daylight' && (
        <div
          aria-hidden="true"
          className="pointer-events-none absolute inset-0"
          style={{
            background:
              'radial-gradient(circle at 20% 20%, #E0EEFF 0%, #F4F7FC 45%, #DCE8FA 100%)',
          }}
        >
          <div
            className="absolute -bottom-[52vh] left-1/2 h-[95vh] w-[130vw] -translate-x-1/2 rounded-[50%] opacity-80"
            style={{
              background:
                'radial-gradient(ellipse at 50% 20%, rgba(59, 130, 246, 0.25), rgba(147, 197, 253, 0.14) 55%, transparent 80%)',
            }}
          />
        </div>
      )}

      {/* Minimal Top-Right Prototype Preview Controls (hidden in WebView2 ?mode=bar) */}
      <aside
        aria-label="Önizleme kontrolleri"
        className={`fixed top-11 right-4 z-20 flex flex-wrap items-center gap-1.5 rounded-2xl px-2.5 py-2 text-[11.5px] ${
          isLightBackdrop ? 'sertachui-popover-light' : 'sertachui-popover-dark'
        }`}
      >
        <span
          className={`px-1.5 font-medium ${
            isLightBackdrop ? 'text-slate-500' : 'text-white/55'
          }`}
        >
          Önizleme
        </span>

        <div
          className={`flex items-center rounded-xl p-0.5 ${
            isLightBackdrop ? 'bg-slate-900/6' : 'bg-white/8'
          }`}
        >
          {(
            [
              ['cosmic', 'Kozmik'],
              ['daylight', 'Açık'],
              ['transparent', 'Şeffaf'],
            ] as const
          ).map(([mode, label]) => (
            <button
              key={mode}
              type="button"
              onClick={() => {
                onBackdropChange(mode);
                if (mode === 'daylight') onThemeChange('light');
                if (mode === 'cosmic') onThemeChange('dark');
              }}
              className={`rounded-lg px-2 py-1 transition-colors ${
                backdrop === mode
                  ? isLightBackdrop
                    ? 'bg-white text-slate-900 shadow-xs'
                    : 'bg-white/18 text-white'
                  : isLightBackdrop
                    ? 'text-slate-600 hover:text-slate-900'
                    : 'text-white/65 hover:text-white'
              }`}
            >
              {label}
            </button>
          ))}
        </div>

        <button
          type="button"
          onClick={() =>
            onThemeChange(navbarTheme === 'dark' ? 'light' : 'dark')
          }
          title="Navbar cam temasını değiştir"
          className={`flex items-center gap-1 rounded-xl px-2.5 py-1 transition-colors ${
            isLightBackdrop
              ? 'bg-slate-900/6 text-slate-700 hover:bg-slate-900/12'
              : 'bg-white/8 text-white/85 hover:bg-white/15'
          }`}
        >
          {navbarTheme === 'dark' ? (
            <Moon className="h-3.5 w-3.5" aria-hidden="true" />
          ) : (
            <Sun className="h-3.5 w-3.5" aria-hidden="true" />
          )}
          <span>{navbarTheme === 'dark' ? 'Koyu Cam' : 'Açık Cam'}</span>
        </button>

        <button
          type="button"
          onClick={() => sertachUIBridge.simulateExternalWindow()}
          title="Dock'a yeni açık Windows uygulaması simüle et"
          className={`flex items-center gap-1 rounded-xl px-2.5 py-1 transition-colors ${
            isLightBackdrop
              ? 'bg-sky-600/12 text-sky-700 hover:bg-sky-600/20'
              : 'bg-sky-500/20 text-sky-300 hover:bg-sky-500/30'
          }`}
        >
          <Plus className="h-3.5 w-3.5" aria-hidden="true" />
          <span>Pencere Aç</span>
        </button>

        <button
          type="button"
          onClick={onToggleFullscreenHide}
          title="Tam ekran oyun/video otomatik gizleme testi"
          className={`flex items-center gap-1 rounded-xl px-2.5 py-1 transition-colors ${
            fullscreenHidden
              ? 'bg-amber-500/25 text-amber-300'
              : isLightBackdrop
                ? 'bg-slate-900/6 text-slate-700 hover:bg-slate-900/12'
                : 'bg-white/8 text-white/85 hover:bg-white/15'
          }`}
        >
          {fullscreenHidden ? (
            <Eye className="h-3.5 w-3.5" aria-hidden="true" />
          ) : (
            <EyeOff className="h-3.5 w-3.5" aria-hidden="true" />
          )}
          <span>{fullscreenHidden ? 'Barı Göster' : 'Tam Ekran Gizle'}</span>
        </button>
      </aside>

      {/* Subtle top-left active window & interaction hint */}
      <div
        className={`fixed top-11 left-4 z-20 flex items-center gap-2 rounded-2xl px-3 py-2 text-[12px] ${
          isLightBackdrop ? 'sertachui-popover-light' : 'sertachui-popover-dark'
        }`}
      >
        <Layers className="h-3.5 w-3.5 text-sky-400" aria-hidden="true" />
        <span className="font-medium">sertachUI Prototip</span>
        <span
          className={isLightBackdrop ? 'text-slate-400' : 'text-white/30'}
          aria-hidden="true"
        >
          •
        </span>
        <span
          className={isLightBackdrop ? 'text-slate-600' : 'text-white/70'}
        >
          {focusedApp
            ? `Aktif: ${focusedApp.windowTitle ?? focusedApp.name}`
            : 'Aktif pencere yok (Masaüstü)'}
        </span>
      </div>

      {/* Ephemeral Shell Bridge Feedback Pill right above navbar */}
      <AnimatePresence>
        {shell.lastFeedback && visibleFeedbackId === shell.lastFeedback.id && (
          <motion.div
            key={shell.lastFeedback.id}
            role="status"
            aria-live="polite"
            initial={{ opacity: 0, y: 10, scale: 0.96 }}
            animate={{ opacity: 1, y: 0, scale: 1 }}
            exit={{ opacity: 0, y: 8, scale: 0.96 }}
            transition={{ type: 'spring', stiffness: 460, damping: 34 }}
            className={`pointer-events-none fixed bottom-[64px] left-1/2 z-20 flex -translate-x-1/2 items-center gap-2 rounded-2xl px-3.5 py-2 text-[12px] ${
              isLightBackdrop ? 'sertachui-popover-light' : 'sertachui-popover-dark'
            }`}
          >
            <span className="h-1.5 w-1.5 rounded-full bg-sky-400" />
            <span className="font-medium">{shell.lastFeedback.label}</span>
            {shell.lastFeedback.detail && (
              <span
                className={
                  isLightBackdrop ? 'text-slate-500' : 'text-white/55'
                }
              >
                — {shell.lastFeedback.detail}
              </span>
            )}
          </motion.div>
        )}
      </AnimatePresence>
    </div>
  );
}
