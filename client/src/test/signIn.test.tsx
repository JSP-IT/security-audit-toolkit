// @vitest-environment jsdom
// @vitest-environment-options {"url": "http://audit.example.localhost:8510/o/1/risks?status=open#list"}
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App } from '../App';
import { leave, takeNotice } from '../singleSignOn';

vi.mock('../singleSignOn', async (original) => ({ ...(await original<typeof import('../singleSignOn')>()), leave: vi.fn() }));

const Address = '/auth/oidc/login?next=%2Fo%2F1%2Frisks%3Fstatus%3Dopen%23list&ui=en';
let info = { version: '1', needsSetup: false, demo: false, maxUploadBytes: 1, localLogin: true, singleSignOn: null as { name: string | null } | null };
let automatic = { redirect: false, signedOut: false };
let me: object | null = null;
let posts: string[] = [];

beforeEach(() => {
  localStorage.clear();
  window.history.replaceState(null, '', '/o/1/risks?status=open#list');
  info = { ...info, needsSetup: false, localLogin: true, singleSignOn: null };
  automatic = { redirect: false, signedOut: false };
  me = null;
  posts = [];
  vi.mocked(leave).mockClear();
  vi.stubGlobal('fetch', (address: string, init: { method: string }) => {
    const path = address.replace('/api/v1/', '');
    if (init.method === 'POST') posts.push(path);
    const answers: Record<string, unknown> = { info, 'sign-in/automatic': automatic, 'me/sign-out': { redirect: 'https://auth.example.com/logout' }, 'me/sessions': [] };
    if (path === 'me' && !me) return Promise.resolve(Response.json({ code: 'signed_out' }, { status: 401 }));
    return Promise.resolve(path === 'me' ? Response.json(me) : path in answers ? Response.json(answers[path]) : Response.json({ code: 'not_found' }, { status: 404 }));
  });
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const heading = (name: string) => screen.findByRole('heading', { level: 1, name });
const password = () => screen.queryByLabelText('Password');

describe('the sign-in page', () => {
  it('has only the password without single sign-on', async () => {
    render(<App />);
    await heading('Sign in');
    expect(password()).toBeTruthy();
    expect(screen.queryByRole('link')).toBeNull();
    expect(posts).toEqual([]);
  });

  it('has both ways, and the button knows the page and the language', async () => {
    info = { ...info, singleSignOn: { name: 'Company account' } };
    render(<App />);
    await heading('Sign in');
    expect(screen.getByRole('link', { name: 'Sign in with Company account' }).getAttribute('href')).toBe(Address);
    expect(password()).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Suomeksi' }));
    expect(screen.getByRole('link', { name: 'Kirjaudu: Company account' }).getAttribute('href')).toBe(Address.replace('ui=en', 'ui=fi'));
    expect(leave).not.toHaveBeenCalled();
  });

  it('goes straight to the provider when there is nothing to ask', async () => {
    info = { ...info, localLogin: false, singleSignOn: { name: null } };
    automatic = { redirect: true, signedOut: false };
    render(<App />);
    await waitFor(() => { expect(leave).toHaveBeenCalledWith(Address); });
    expect(posts).toEqual(['sign-in/automatic']);
    expect(screen.queryByRole('heading')).toBeNull();
  });

  it('stays after signing out and says so', async () => {
    info = { ...info, localLogin: false, singleSignOn: { name: null } };
    automatic = { redirect: false, signedOut: true };
    render(<App />);
    await heading('Sign in');
    expect(screen.getByText('You have signed out.')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Sign in with single sign-on' })).toBeTruthy();
    expect(password()).toBeNull();
    expect(leave).not.toHaveBeenCalled();
  });

  it('stays with a message of the server, which is taken from the page once', async () => {
    info = { ...info, localLogin: false, singleSignOn: { name: null } };
    automatic = { redirect: true, signedOut: false };
    window.history.replaceState(null, '', '/auth/oidc/callback?code=1&state=2');
    const root = document.createElement('div');
    root.dataset.notice = 'sso_no_access';
    const notice = takeNotice(root);
    expect([notice, takeNotice(root), window.location.pathname + window.location.search]).toEqual(['sso_no_access', null, '/']);
    render(<App notice={notice} />);
    await heading('Sign in');
    expect(screen.getByText('You do not have access to this application. Ask your administrator.')).toBeTruthy();
    expect(posts).toEqual([]);
    expect(leave).not.toHaveBeenCalled();
  });

  it('offers single sign-on also before there is an administrator', async () => {
    info = { ...info, needsSetup: true, singleSignOn: { name: null } };
    render(<App />);
    await heading('First administrator');
    expect(screen.getByRole('link', { name: 'Sign in with single sign-on' })).toBeTruthy();
  });
});

describe('a person from the provider', () => {
  it('does not show the import form to a viewer who opens its address', async () => {
    const open = (role: string) => {
      me = { id: '1', name: 'Leena Lukija', email: 'leena@example.com', language: 'en', isPlatformAdmin: false, totpEnabled: false, hasPassword: true, singleSignOn: false, organizations: [{ id: '1', name: 'Example', role }] };
      window.history.replaceState(null, '', '/o/1/imports/new');
      render(<App />);
    };
    open('viewer');
    expect(await screen.findByText('Your role does not allow this.')).toBeTruthy();
    expect(screen.queryByRole('heading', { level: 1, name: 'Import a report' })).toBeNull();
    cleanup();
    open('contributor');
    await heading('Import a report');
  });

  it('has no password here, cannot change the name, and signs out at the provider too', async () => {
    info = { ...info, singleSignOn: { name: null } };
    me = { id: '1', name: 'Aino Admin', email: 'aino@example.com', language: 'en', isPlatformAdmin: false, totpEnabled: false, hasPassword: false, singleSignOn: true, organizations: [] };
    window.history.replaceState(null, '', '/account');
    render(<App />);
    await heading('Own account');
    expect((screen.getByLabelText(/^Name/) as unknown as HTMLInputElement).readOnly).toBe(true);
    expect(screen.queryByRole('heading', { name: 'Password' })).toBeNull();
    expect(screen.queryByRole('heading', { name: 'Two-step sign-in' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Sign out' }));
    await waitFor(() => { expect(leave).toHaveBeenCalledWith('https://auth.example.com/logout'); });
  });
});
