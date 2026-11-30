import { createContext, useContext } from 'react';
import type { Me } from '../api/types';

export type Connection = 'connected' | 'reconnecting' | 'disconnected';

export interface AppState {
  me: Me;
  dark: boolean;
  /** Polling interval in ms, or false when automatic refresh is off. */
  refreshMs: number | false;
  connection: Connection;
  can: (permission: string) => boolean;
}

export const AppContext = createContext<AppState | null>(null);

export function useApp(): AppState {
  const value = useContext(AppContext);
  if (!value) throw new Error('AppContext is missing.');
  return value;
}
