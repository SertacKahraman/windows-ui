import { useMemo, useState } from 'react';
import { DesktopSurface } from './components/Desktop/DesktopSurface';
import {
  DesktopStage,
  type BackdropMode,
} from './components/DesktopBackdrop/DesktopStage';
import { SertachUINavbar } from './components/Navbar/SertachUINavbar';
import { SertachUITopBar } from './components/TopBar/SertachUITopBar';
import { useSertachUI } from './hooks/useSertachUI';

type RenderMode = 'preview' | 'topbar' | 'dock' | 'desktop' | 'bar';

export function App() {
  const shell = useSertachUI();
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
        <SertachUITopBar shell={shell} theme={effectiveTheme} />
      </main>
    );
  }

  if (renderMode === 'dock' || renderMode === 'bar') {
    return (
      <main className="relative h-screen w-screen overflow-hidden bg-transparent">
        <SertachUINavbar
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

      <SertachUITopBar shell={shell} theme={effectiveTheme} />
      <SertachUINavbar
        shell={shell}
        theme={effectiveTheme}
        autoHidden={fullscreenHidden}
        dockOnly
      />
    </main>
  );
}

export default App;
