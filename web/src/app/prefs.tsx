import { createContext, useContext } from 'react';
import type { Mode } from '../theme/tokens';

export interface UiPrefs {
  mode: Mode;
  setMode: (mode: Mode) => void;
}

export const UiPrefsContext = createContext<UiPrefs>({ mode: 'light', setMode: () => undefined });

export function useUiPrefs(): UiPrefs {
  return useContext(UiPrefsContext);
}
