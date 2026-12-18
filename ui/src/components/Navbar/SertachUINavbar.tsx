import { motion } from 'framer-motion';
import type { SertachUIState, ShellThemeMode } from '../../bridge/types';
import { useClock } from '../../hooks/useClock';
import { getLocaleCulture, tr } from '../../i18n/i18n';
import { CenterDock } from './CenterDock';
import { LeftZone } from './LeftZone';
import { RightTray } from './RightTray';

interface SertachUINavbarProps {
  shell: SertachUIState;
  theme: ShellThemeMode;
  autoHidden?: boolean;
  dockOnly?: boolean;
}

export function SertachUINavbar({
  shell,
  theme,
  autoHidden = false,
  dockOnly = false,
}: SertachUINavbarProps) {
  const clock = useClock(getLocaleCulture(shell.locale));

  const inverted = Boolean(shell.settings.invertedLayout);
  const isAdaptive = shell.isNativeHost && theme === 'adaptive';
  const isFloatingTransparent =
    shell.isNativeHost && (theme === 'adaptive' || theme === 'scrim');

  const staticFg: 'dark' | 'light' = theme === 'light' ? 'light' : 'dark';
  const leftTheme = isAdaptive ? shell.adaptiveZones.left : staticFg;
  const centerTheme = isAdaptive ? shell.adaptiveZones.center : staticFg;
  const rightTheme = isAdaptive ? shell.adaptiveZones.right : staticFg;

  const surfaceClass = shell.isNativeHost
    ? theme === 'light'
      ? inverted
        ? 'sertachui-topbar-native-light'
        : 'sertachui-bar-native-light'
      : theme === 'dark'
        ? inverted
          ? 'sertachui-topbar-native-dark'
          : 'sertachui-bar-native-dark'
        : theme === 'scrim'
          ? inverted
            ? 'sertachui-topbar-native-scrim'
            : 'sertachui-bar-native-scrim'
          : 'sertachui-bar-native-adaptive'
    : theme === 'light'
      ? 'sertachui-bar-light'
      : 'sertachui-bar-dark';

  return (
    <motion.header
      role="region"
      aria-label={inverted ? tr(shell.locale, 'dock.ariaTop') : tr(shell.locale, 'dock.ariaBottom')}
      initial={false}
      animate={{
        y: autoHidden ? (inverted ? -64 : 64) : 0,
        opacity: autoHidden ? 0 : 1,
      }}
      transition={{ type: 'spring', stiffness: 460, damping: 36, mass: 0.7 }}
      className={`fixed right-0 ${inverted ? 'top-0' : 'bottom-0'} left-0 z-30 ${
        dockOnly ? 'flex items-center justify-center' : 'grid grid-cols-[1fr_auto_1fr] items-center'
      } ${shell.isNativeHost ? 'h-full' : 'h-[56px]'} ${surfaceClass}`}
    >
      {!dockOnly && (
        <LeftZone theme={leftTheme} floatingContrast={isFloatingTransparent} />
      )}
      <CenterDock
        apps={shell.apps}
        dayOfMonth={clock.dayOfMonth}
        theme={centerTheme}
        iconStyle={shell.settings.iconStyle}
        isNativeHost={shell.isNativeHost}
        inverted={inverted}
        magnification={shell.settings.dockMagnification ?? true}
        locale={shell.locale}
      />
      {!dockOnly && (
        <RightTray
          system={shell.system}
          clock={clock}
          theme={rightTheme}
          isNativeHost={shell.isNativeHost}
          floatingContrast={isFloatingTransparent}
        />
      )}
    </motion.header>
  );
}
