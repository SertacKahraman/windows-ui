import { useEffect, useState } from 'react';
import { sertachUIBridge } from '../bridge/sertachUIBridge';
import type { SertachUIState } from '../bridge/types';

export function useSertachUI(): SertachUIState {
  const [state, setState] = useState<SertachUIState>(() =>
    sertachUIBridge.getState()
  );

  useEffect(() => {
    return sertachUIBridge.subscribe(setState);
  }, []);

  return state;
}
