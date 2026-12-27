import { createContext, use, useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import { share, useShared, type Language } from '../preferences';
import { en } from './en';
import { fi } from './fi';
import { serverMessage } from './server';

export type Key = keyof typeof en;
export type { Language };
const Texts: Record<Language, Record<Key, string>> = { en, fi };
const Locales: Record<Language, string> = { en: 'en-GB', fi: 'fi-FI' };

function stored(): Language {
  const chosen = localStorage.getItem('language') ?? navigator.language;
  return chosen.startsWith('fi') ? 'fi' : 'en';
}

export function has(key: string): key is Key {
  return Object.hasOwn(en, key);
}

function make(language: Language) {
  const texts = Texts[language];
  const locale = Locales[language];
  const day = new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeZone: 'UTC' });
  const moment = new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short' });
  const month = new Intl.DateTimeFormat(locale, { month: 'short', year: '2-digit', timeZone: 'UTC' });
  const number = new Intl.NumberFormat(locale, { maximumFractionDigits: 1 });
  const share = new Intl.NumberFormat(locale, { style: 'percent', maximumFractionDigits: 1 });

  /** The text of the key. With n = 1 the text of key_one is used, when there is one. */
  const t = (key: Key, values: Record<string, string | number> = {}): string => {
    const single = `${key}_one`;
    const text = values.n === 1 && has(single) ? texts[single] : texts[key];
    return text.replace(/\{(\w+)\}/g, (_, name: string) => {
      const value = values[name];
      return typeof value === 'number' ? number.format(value) : (value ?? '');
    });
  };
  /** For keys that are put together from a value of the server. An unknown value is shown as it is. */
  const tk = (prefix: string, value: string): string => {
    const key = `${prefix}.${value}`;
    return has(key) ? texts[key] : value;
  };
  return {
    language,
    t,
    tk,
    /** A text of the audit log, where a value such as {role.auditor} is the name of its text. */
    named: (text: string): string => text.replace(/\{(\w+\.[\w-]+)\}/g, (all, key: string) => (has(key) ? texts[key] : all)),
    date: (value: string | null | undefined): string => (value ? day.format(new Date(`${value.slice(0, 10)}T00:00:00Z`)) : '–'),
    time: (value: string | null | undefined): string => (value ? moment.format(new Date(value)) : '–'),
    month: (value: string): string => month.format(new Date(`${value.slice(0, 7)}-01T00:00:00Z`)),
    number: (value: number): string => number.format(value),
    percent: (value: number | null | undefined): string => (value === null || value === undefined ? '–' : share.format(value / 100)),
    size: (bytes: number): string => (bytes < 1024 * 1024 ? `${number.format(Math.max(bytes / 1024, 0.1))} kB` : `${number.format(bytes / 1024 / 1024)} MB`),
    error: (error: unknown): string => {
      if (!(error instanceof ApiError)) return texts['error.error'];
      const key = `error.${error.code}`;
      const { adapter } = error.values;
      if (error.code !== 'invalid' && has(key)) return t(key, adapter ? { ...error.values, adapter: tk('adapter', adapter) } : error.values);
      return serverMessage(error.message, language);
    },
    field: (message: string): string => serverMessage(message, language),
  };
}

export type I18n = ReturnType<typeof make>;

/** The switch of the application: other applications hear of it too, unless the language only comes from the person's account. */
export type SetLanguage = (language: Language, own?: boolean) => void;

const Context = createContext<{ i18n: I18n; setLanguage: SetLanguage } | null>(null);

export function LanguageProvider({ children }: { children: ReactNode }) {
  const [own, setOwn] = useState<Language>(stored);
  const language = useShared().language ?? own;
  useEffect(() => {
    document.documentElement.lang = language;
  }, [language]);
  const setLanguage = useCallback<SetLanguage>((next, switched = true) => {
    localStorage.setItem('language', next);
    setOwn(next);
    if (switched) share('language', next);
  }, []);
  const value = useMemo(() => ({ i18n: make(language), setLanguage }), [language, setLanguage]);
  return <Context value={value}>{children}</Context>;
}

export function useText(): I18n {
  const context = use(Context);
  if (!context) throw new Error('No language');
  return context.i18n;
}

export function useSetLanguage(): SetLanguage {
  const context = use(Context);
  if (!context) throw new Error('No language');
  return context.setLanguage;
}
