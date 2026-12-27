import { useSyncExternalStore } from 'react';
import { changed, isTheme, share, shared, subscribe, type Theme } from './preferences';

export type { Theme };

export function theme(): Theme {
  const own = localStorage.getItem('theme');
  return shared().theme ?? (isTheme(own) ? own : 'system');
}

export function useTheme(): Theme {
  return useSyncExternalStore(subscribe, theme);
}

/** Takes the present choice into use. public/theme.js does the same before the first paint. */
export function applyTheme(): void {
  const value = theme();
  if (value === 'system') delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = value;
}

export function setTheme(value: Theme): void {
  if (value === 'system') localStorage.removeItem('theme');
  else localStorage.setItem('theme', value);
  share('theme', value);
  applyTheme();
  changed();
}
