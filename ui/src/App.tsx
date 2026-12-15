import { useMemo, useState } from 'react';
import { DesktopSurface } from './components/Desktop/DesktopSurface';
import {
  DesktopStage,
  type BackdropMode,
} from './components/DesktopBackdrop/DesktopStage';
import { HarmonyNavbar } from './components/Navbar/HarmonyNavbar';
import { HarmonyTopBar } from './components/TopBar/HarmonyTopBar';
import { useHarmonyShell } from './hooks/useHarmonyShell';

type RenderMode = 'preview' | 'topbar' | 'dock' | 'desktop' | 'bar';

export function App() {
  const shell = useHarmonyShell();
  const [backdrop, setBackdrop] = useState<BackdropMode>('cosmic');
  const [navbarTheme, setNavbarTheme] = useState<'dark' | 'light'>('dark');
  const [fullscreenHidden, setFullscreenHidden] = useState(false);

  const renderMode = useMemo<RenderMode>(() => {
    if (typeof window === 'undefined') return 'preview';
    const mode = new URLSearchParams(window.location.search).get('mode');
    if (mode === 'topbar') return 'topbar';
    if (mode === 'dock') return 'dock';
    if (mode === 'desktop') return 'desktop';
    if (mode === 'bar') return 'bar';
    return shell.isNativeHost ? 'dock' : 'preview';
  }, [shell.isNativeHost]);

  const effectiveTheme = shell.isNativeHost ? shell.settings.theme : navbarTheme;

  if (renderMode === 'desktop') {
    return (
      <main className="relative h-screen w-screen overflow-hidden bg-transparent">
        <DesktopSurface shell={shell} />
      </main>
    );
  }

  if (renderMode === 'topbar') {
    return (
      <main className="relative h-screen w-screen overflow-hidden bg-transparent">
        <HarmonyTopBar shell={shell} theme={effectiveTheme} />
      </main>
    );
  }

  if (renderMode === 'dock' || renderMode === 'bar') {
    return (
      <main className="relative h-screen w-screen overflow-hidden bg-transparent">
        <HarmonyNavbar
          shell={shell}
          theme={effectiveTheme}
          autoHidden={shell.dockHidden}
          dockOnly={renderMode === 'dock'}
        />
      </main>
    );
  }

  return (
    <main className="relative h-screen w-screen overflow-hidden bg-transparent">
      <DesktopStage
        shell={shell}
        backdrop={backdrop}
        navbarTheme={navbarTheme}
        fullscreenHidden={fullscreenHidden}
        onBackdropChange={setBackdrop}
        onThemeChange={setNavbarTheme}
        onToggleFullscreenHide={() => setFullscreenHidden((prev) => !prev)}
      />

      {fullscreenHidden && (
        <div
          aria-hidden="true"
          onMouseEnter={() => setFullscreenHidden(false)}
          className="fixed right-0 bottom-0 left-0 z-20 h-3"
        />
      )}

      <HarmonyTopBar shell={shell} theme={effectiveTheme} />
      <HarmonyNavbar
        shell={shell}
        theme={effectiveTheme}
        autoHidden={fullscreenHidden}
        dockOnly
      />
    </main>
  );
}

export default App;
