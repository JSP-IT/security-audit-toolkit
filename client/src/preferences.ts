import { useSyncExternalStore } from 'react';

export type Language = 'en' | 'fi';
export type Theme = 'system' | 'light' | 'dark';

/**
 * The language and the theme can be shared with other applications under the same parent domain. The start page of AI Security
 * Workbench makes the cookie. This application never makes it, so alone everything works from its own settings.
 */
export interface Shared {
  language: Language | null;
  theme: Theme | null;
}

const Cookie = 'workbench_preferences';
const Year = 365 * 24 * 60 * 60;

export const isLanguage = (value: unknown): value is Language => value === 'en' || value === 'fi';
export const isTheme = (value: unknown): value is Theme => value === 'system' || value === 'light' || value === 'dark';

/** The values of the cookie, when it belongs to a domain that this page is in. */
function cookie(): URLSearchParams | null {
  const text = document.cookie.split('; ').find((part) => part.startsWith(`${Cookie}=`));
  if (!text) return null;
  const values = new URLSearchParams(text.slice(Cookie.length + 1));
  const domain = values.get('domain');
  const host = window.location.hostname;
  return domain && (host === domain || host.endsWith(`.${domain}`)) ? values : null;
}

function read(): Shared {
  const values = cookie();
  const [language, theme] = [values?.get('language'), values?.get('theme')];
  return { language: isLanguage(language) ? language : null, theme: isTheme(theme) ? theme : null };
}

let current = read();
const listeners = new Set<() => void>();

export function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

export function changed(): void {
  for (const listener of listeners) listener();
}

/** Reads the cookie again: another application or the start page can have changed it. */
export function refresh(): void {
  const next = read();
  if (next.language === current.language && next.theme === current.theme) return;
  current = next;
  changed();
}

export const shared = (): Shared => current;

export function useShared(): Shared {
  return useSyncExternalStore(subscribe, shared);
}

/** Tells the other applications what was chosen here. Without the cookie this does nothing. */
export function share(name: 'language' | 'theme', value: string): void {
  const values = cookie();
  if (!values) return;
  values.set(name, value);
  const secure = window.location.protocol === 'https:' ? '; Secure' : '';
  document.cookie = `${Cookie}=${values.toString()}; Domain=${values.get('domain') ?? ''}; Path=/; Max-Age=${String(Year)}; SameSite=Lax${secure}`;
  refresh();
}

/** The cookie has no event of its own, so it is read again when the person comes back to this page. */
export function follow(): () => void {
  const visible = () => {
    if (document.visibilityState === 'visible') refresh();
  };
  window.addEventListener('focus', refresh);
  document.addEventListener('visibilitychange', visible);
  return () => {
    window.removeEventListener('focus', refresh);
    document.removeEventListener('visibilitychange', visible);
  };
}
