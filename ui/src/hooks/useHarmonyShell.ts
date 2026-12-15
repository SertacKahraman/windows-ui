import { useEffect, useState } from 'react';
import { harmonyBridge } from '../bridge/harmonyBridge';
import type { HarmonyShellState } from '../bridge/types';

export function useHarmonyShell(): HarmonyShellState {
  const [state, setState] = useState<HarmonyShellState>(() =>
    harmonyBridge.getState()
  );

  useEffect(() => {
    return harmonyBridge.subscribe(setState);
  }, []);

  return state;
}
