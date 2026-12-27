// @vitest-environment jsdom
// @vitest-environment-options {"url": "http://audit.workbench.localhost:8510/account"}
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App } from '../App';
import { follow, refresh, subscribe } from '../preferences';
import { applyTheme, setTheme, theme } from '../theme';

const Domain = 'workbench.localhost';
const root = document.documentElement;
const early = readFileSync(join(import.meta.dirname, '../../public/theme.js'), 'utf8');

const cookie = (value: string, domain = Domain) => {
  document.cookie = `workbench_preferences=${value}; Domain=${domain}; Path=/`;
};
const given = (language: string, theme: string, domain = Domain) => { cookie(`language=${language}&theme=${theme}&domain=${domain}`); };
const values = () => Object.fromEntries(new URLSearchParams(document.cookie.replace('workbench_preferences=', '')));

let me = { id: '1', name: 'Aino Admin', email: 'aino@example.com', language: 'en', isPlatformAdmin: false, totpEnabled: false, hasPassword: true, singleSignOn: false, organizations: [] as object[] };
let puts: Record<string, unknown>[] = [];
let stop: (() => void)[] = [];

/** The whole application at /account, as main.tsx starts it. */
async function start(heading: string) {
  refresh();
  applyTheme();
  stop.push(subscribe(applyTheme), follow());
  render(<App />);
  await screen.findByRole('heading', { level: 1, name: heading });
}

const back = async () => {
  await act(async () => {
    window.dispatchEvent(new Event('focus'));
    await Promise.resolve();
  });
};

beforeEach(() => {
  me = { ...me, language: 'en' };
  puts = [];
  vi.stubGlobal('fetch', (address: string, init: { method: string; body?: string }) => {
    const path = address.replace('/api/v1/', '');
    if (path === 'me' && init.method === 'PUT') {
      const change = JSON.parse(init.body ?? '') as Record<string, unknown>;
      puts.push(change);
      me = { ...me, ...change };
      return Promise.resolve(new Response(null, { status: 200 }));
    }
    const answers: Record<string, unknown> = { me, info: { version: '1', needsSetup: false, demo: false, maxUploadBytes: 1, localLogin: true, singleSignOn: null }, 'me/sessions': [] };
    return Promise.resolve(path in answers ? Response.json(answers[path]) : Response.json({ code: 'not_found' }, { status: 404 }));
  });
});

afterEach(() => {
  for (const undo of stop) undo();
  stop = [];
  document.cookie = `workbench_preferences=; Domain=${Domain}; Path=/; Max-Age=0`;
  document.cookie = 'workbench_preferences=; Path=/; Max-Age=0';
  refresh();
  delete root.dataset.theme;
  vi.unstubAllGlobals();
});

describe('alone', () => {
  it('works from its own settings and never makes the cookie', async () => {
    localStorage.setItem('theme', 'dark');
    await start('Own account');
    expect(root.dataset.theme).toBe('dark');
    fireEvent.click(screen.getByRole('button', { name: 'Use the light theme' }));
    expect(root.dataset.theme).toBe('light');
    expect(localStorage.getItem('theme')).toBe('light');
    fireEvent.change(screen.getByLabelText(/^Language/), { target: { value: 'fi' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Save' })[0] as HTMLElement);
    await waitFor(() => { expect(root.lang).toBe('fi'); });
    expect(puts).toEqual([{ name: 'Aino Admin', language: 'fi' }]);
    expect(document.cookie).toBe('');
  });
});

describe('with the start page', () => {
  it('lets the cookie win at the start and saves its language for the person', async () => {
    localStorage.setItem('theme', 'light');
    localStorage.setItem('language', 'en');
    given('fi', 'dark');
    await start('Oma tunnus');
    expect([root.lang, root.dataset.theme]).toEqual(['fi', 'dark']);
    await waitFor(() => { expect(puts).toEqual([{ language: 'fi' }]); });
    expect(localStorage.getItem('theme')).toBe('light');
    expect(values()).toEqual({ language: 'fi', theme: 'dark', domain: Domain });
  });

  it('takes a change into use when the person comes back, and keeps what is being written', async () => {
    given('en', 'light');
    await start('Own account');
    const name = screen.getByLabelText('Name');
    fireEvent.change(name, { target: { value: 'Aino A' } });
    given('fi', 'dark');
    await back();
    await screen.findByRole('heading', { level: 1, name: 'Oma tunnus' });
    expect(root.dataset.theme).toBe('dark');
    await waitFor(() => { expect((screen.getByLabelText(/^Kieli/) as unknown as HTMLSelectElement).value).toBe('fi'); });
    expect((screen.getByLabelText(/^Ulkoasu/) as unknown as HTMLSelectElement).value).toBe('dark');
    expect(screen.getByLabelText('Nimi')).toBe(name);
    expect((name as HTMLInputElement).value).toBe('Aino A');
    // The half-written name was not saved with the language.
    expect(puts).toEqual([{ language: 'fi' }]);
  });

  it('writes the own choice back and leaves the other parts as they are', async () => {
    cookie(`theme=light&domain=${Domain}&language=en&later=7`);
    await start('Own account');
    fireEvent.click(screen.getByRole('button', { name: 'Use the dark theme' }));
    expect(root.dataset.theme).toBe('dark');
    expect(values()).toEqual({ language: 'en', theme: 'dark', domain: Domain, later: '7' });
    fireEvent.change(screen.getByLabelText(/^Language/), { target: { value: 'fi' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Save' })[0] as HTMLElement);
    await screen.findByRole('heading', { level: 1, name: 'Oma tunnus' });
    expect(values()).toEqual({ language: 'fi', theme: 'dark', domain: Domain, later: '7' });
    expect(me).toMatchObject({ name: 'Aino Admin', language: 'fi' });
    expect(puts.every((put) => put.language === 'fi')).toBe(true);
  });

  it('checks each part separately', async () => {
    localStorage.setItem('theme', 'dark');
    given('sv', 'light');
    await start('Own account');
    expect([root.lang, root.dataset.theme]).toEqual(['en', 'light']);
    // The language of the person's account is not a choice made here, so it is not told to the others.
    expect(values().language).toBe('sv');
    given('fi', 'blue');
    await back();
    await waitFor(() => { expect(root.lang).toBe('fi'); });
    expect(root.dataset.theme).toBe('dark');
  });

  it('ignores a cookie of a foreign domain and does not write it', async () => {
    document.cookie = 'workbench_preferences=language=fi&theme=dark&domain=example.com; Path=/';
    const before = document.cookie;
    await start('Own account');
    expect([root.lang, root.dataset.theme]).toEqual(['en', undefined]);
    act(() => { setTheme('light'); });
    expect(root.dataset.theme).toBe('light');
    expect(document.cookie).toBe(before);
  });

  it('follows the theme of the device when the start page says so', () => {
    localStorage.setItem('theme', 'dark');
    given('en', 'system');
    refresh();
    expect(theme()).toBe('system');
  });
});

it('shows the same theme before the first paint as after it', () => {
  for (const own of [null, 'light', 'dark', 'pink']) {
    for (const shared of [null, 'system', 'light', 'dark', 'blue']) {
      for (const domain of [Domain, 'audit.workbench.localhost', 'example.com', 'bench.localhost', '']) {
        localStorage.clear();
        if (own) localStorage.setItem('theme', own);
        document.cookie = 'workbench_preferences=; Path=/; Max-Age=0';
        if (shared) document.cookie = `workbench_preferences=language=fi&theme=${shared}&domain=${domain}; Path=/`;
        delete root.dataset.theme;
        window.eval(early);
        const first = root.dataset.theme;
        refresh();
        applyTheme();
        expect(first, `${String(own)} ${String(shared)} ${domain}`).toBe(root.dataset.theme);
      }
    }
  }
});
