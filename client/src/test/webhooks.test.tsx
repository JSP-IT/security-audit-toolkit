// @vitest-environment jsdom
// @vitest-environment-options {"url": "http://audit.example.localhost:8510/o/1/settings/webhook"}
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { WebhookRow } from '../api/types';
import { App } from '../App';

const me = {
  id: 'p', name: 'A', email: 'a@example.com', language: 'en', isPlatformAdmin: false, totpEnabled: false, hasPassword: true, singleSignOn: false,
  organizations: [{ id: '1', name: 'Company', role: 'orgAdmin' }],
};
const row = (id: string, name: string, failedLately = 0): WebhookRow => ({
  id, name, url: `https://${id}.example.com/in`, enabled: true, assessmentCompleted: true, riskCritical: false, includeReport: false, secretCreatedAt: '2027-01-01T00:00:00Z', failedLately,
});
let webhooks: WebhookRow[] = [];
let asked: string[] = [];

beforeEach(() => {
  asked = [];
  window.history.replaceState(null, '', '/o/1/settings/webhook');
  vi.stubGlobal('fetch', (address: string, init: { method: string; body?: string }) => {
    const path = address.replace('/api/v1/', '').replace('organizations/1/', '');
    asked.push(`${init.method} ${path}`);
    if (init.method === 'POST' && path === 'webhooks') {
      const sent = JSON.parse(init.body ?? '') as { name: string };
      webhooks = [...webhooks, row('made', sent.name)];
      return Promise.resolve(Response.json({ id: 'made', secret: 'made-by-the-server' }));
    }
    if (path === 'me') return Promise.resolve(Response.json(me));
    if (path === 'info') return Promise.resolve(Response.json({ version: '1', needsSetup: false, demo: false, maxUploadBytes: 1, localLogin: true, singleSignOn: null }));
    if (path === 'organizations/1') return Promise.resolve(Response.json({ id: '1', name: 'Company' }));
    if (path === 'webhooks') return Promise.resolve(Response.json(webhooks));
    if (path.includes('/deliveries')) return Promise.resolve(Response.json({ items: [], page: 1, pageSize: 50, total: 0 }));
    return Promise.resolve(Response.json({ code: 'not_found' }, { status: 404 }));
  });
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe('the webhooks page', () => {
  it('begins with the form, and tells the secret that the server made once on the new page', async () => {
    webhooks = [];
    render(<App />);
    fireEvent.change(await screen.findByLabelText(/^Name/, {}, { timeout: 5000 }), { target: { value: 'Ticket system' } });
    fireEvent.change(screen.getByLabelText(/^Address/), { target: { value: 'https://new.example.com/in' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByDisplayValue('made-by-the-server')).toBeTruthy();
    expect(window.location.pathname).toBe('/o/1/settings/webhook/made');
    for (const close of within(dialog).getAllByRole('button', { name: 'Close' }).slice(0, 1)) fireEvent.click(close);
    await waitFor(() => { expect(screen.queryByDisplayValue('made-by-the-server')).toBeNull(); });
    expect(await screen.findByRole('heading', { name: 'Ticket system' })).toBeTruthy();
  });

  it('leads from the number of failed ones to them', async () => {
    webhooks = [row('a', 'Ticket system', 2), row('b', 'Chat')];
    render(<App />);
    fireEvent.click(await screen.findByRole('link', { name: '2' }));
    expect(await screen.findByRole('heading', { name: 'Ticket system' })).toBeTruthy();
    await waitFor(() => { expect(asked.some((a) => a.startsWith('GET webhooks/a/deliveries?status=failed'))).toBe(true); });
  });

  it('offers no sixth one', async () => {
    webhooks = ['a', 'b', 'c', 'd', 'e'].map((id) => row(id, `Receiver ${id}`));
    render(<App />);
    expect(await screen.findByRole('link', { name: 'Receiver e' })).toBeTruthy();
    expect(screen.queryByRole('link', { name: /Add a webhook/ })).toBeNull();
  });
});
