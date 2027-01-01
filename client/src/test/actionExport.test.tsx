import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { MemoryRouter, Route, Routes } from 'react-router';
import type { ExportChoices, Me } from '../api/types';
import { LanguageProvider } from '../i18n';
import { ExportButton } from '../pages/ActionExport';
import { MeContext, OrgProvider } from '../session';
import { ToastProvider } from '../ui';

const me: Me = {
  id: 'p', name: 'A', email: 'a@example.com', language: 'en', isPlatformAdmin: false, totpEnabled: false, hasPassword: true, singleSignOn: false,
  organizations: [{ id: '1', name: 'Company', role: 'auditor' }],
};
const choices: ExportChoices = {
  total: 2,
  actions: ['Repair the job', 'Test again'].map((title, i) => ({ id: `a${String(i)}`, title, instructions: `How to: ${title}`, dueOn: null, severity: 'high', risk: { number: 7, title: 'No backup' }, url: null })),
};

afterEach(() => { vi.unstubAllGlobals(); });

describe('actions as a file', () => {
  it('shows what goes to the file, and asks for the chosen ones only', async () => {
    const sent: unknown[] = [];
    vi.stubGlobal('fetch', (address: string, init: { method: string; body?: string }) => {
      sent.push([init.method, address, init.body]);
      return Promise.resolve(init.method === 'GET' ? Response.json(choices) : Response.json({ code: 'action_finished', title: 'x' }, { status: 409 }));
    });
    render(
      <QueryClientProvider client={new QueryClient()}>
        <LanguageProvider>
          <ToastProvider>
            <MeContext value={me}>
              <MemoryRouter initialEntries={['/o/1']}>
                <Routes>
                  <Route path="/o/:org" element={<OrgProvider missing={null}><ExportButton query={{ riskId: 'r', search: '' }} /></OrgProvider>} />
                </Routes>
              </MemoryRouter>
            </MeContext>
          </ToastProvider>
        </LanguageProvider>
      </QueryClientProvider>,
    );
    fireEvent.click(screen.getByRole('button', { name: 'Take to another application' }));
    expect(await screen.findByText('How to: Test again')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Save a file (0)' })).toHaveProperty('disabled', true);
    fireEvent.click(screen.getByRole('button', { name: 'Choose all' }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Repair the job' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save a file (1)' }));
    await waitFor(() => { expect(screen.getByRole('alert').textContent).toBe('A chosen action is already done. Choose again.'); });
    expect(sent).toEqual([
      ['GET', '/api/v1/organizations/1/actions/export?riskId=r', undefined],
      ['POST', '/api/v1/organizations/1/actions/export', '{"ids":["a1"]}'],
    ]);
  });
});
