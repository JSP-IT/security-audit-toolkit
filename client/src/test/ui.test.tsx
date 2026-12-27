import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import { RiskChart, ScoreChart, SeverityChart } from '../charts';
import { LanguageProvider } from '../i18n';
import { ConfirmDialog, Form, Input, List, ToastProvider, useFilters } from '../ui';

function show(children: ReactNode, path = '/') {
  return render(
    <QueryClientProvider client={new QueryClient()}>
      <LanguageProvider>
        <ToastProvider>
          <MemoryRouter initialEntries={[path]}>{children}</MemoryRouter>
        </ToastProvider>
      </LanguageProvider>
    </QueryClientProvider>,
  );
}

beforeEach(() => {
  localStorage.setItem('language', 'en');
});

describe('forms', () => {
  it('ties an error of the server to its field and moves the focus there', () => {
    const error = new ApiError(400, 'invalid', 'The request is not valid.', { title: 'This is required.' });
    localStorage.setItem('language', 'fi');
    show(
      <Form onSubmit={() => undefined} error={error}>
        <Input name="name" label="Nimi" />
        <Input name="title" label="Otsikko" hint="Lyhyt" />
      </Form>,
    );
    const field = screen.getByLabelText(/Otsikko/);
    expect(document.activeElement).toBe(field);
    expect(field.getAttribute('aria-invalid')).toBe('true');
    const described = (field.getAttribute('aria-describedby') ?? '').split(' ').map((id) => document.getElementById(id)?.textContent);
    expect(described).toEqual(['Tämä tieto tarvitaan.', 'Lyhyt']);
    expect(screen.getByLabelText(/Nimi/).hasAttribute('aria-invalid')).toBe(false);
  });

  it('asks before a destructive action and stays open when it fails', async () => {
    const save = vi.fn().mockRejectedValueOnce(new ApiError(409, 'in_use', 'x')).mockResolvedValueOnce(undefined);
    const close = vi.fn();
    show(<ConfirmDialog title="Delete it?" text="It cannot be undone." submit="Delete" onSave={save} onClose={close} />);
    const dialog = screen.getByRole('dialog', { name: 'Delete it?' });
    expect(save).not.toHaveBeenCalled();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Delete' }));
    await within(dialog).findByRole('alert');
    expect(close).not.toHaveBeenCalled();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Delete' }));
    await waitFor(() => { expect(close).toHaveBeenCalledOnce(); });
  });
});

function Table() {
  const filters = useFilters();
  return (
    <>
      <List
        label="Things"
        filters={filters}
        defaultSort={{ sort: 'title', down: false }}
        id={(r: { id: string; name: string }) => r.id}
        rows={[{ id: '1', name: 'One' }]}
        columns={[
          { label: 'Title', sort: 'title', render: (r) => r.name },
          { label: 'Score', sort: 'score', down: true, render: () => '5' },
        ]}
      />
      <output data-testid="filters">{`${filters.get('sort')} ${filters.get('descending')} ${filters.get('page')}`}</output>
    </>
  );
}

describe('lists', () => {
  it('sorts from the headings, tells the order and starts again from the first page', () => {
    show(<Table />, '/?page=3');
    expect(screen.getByRole('columnheader', { name: /Title/ }).getAttribute('aria-sort')).toBe('ascending');
    fireEvent.click(screen.getByRole('button', { name: /Score/ }));
    expect(screen.getByTestId('filters').textContent).toMatch(/^score true/);
    expect(screen.getByTestId('filters').textContent).not.toMatch(/3/);
    expect(screen.getByRole('columnheader', { name: /Score/ }).getAttribute('aria-sort')).toBe('descending');
    fireEvent.click(screen.getByRole('button', { name: /Score/ }));
    expect(screen.getByRole('columnheader', { name: /Score/ }).getAttribute('aria-sort')).toBe('ascending');
  });
});

describe('charts', () => {
  it('tells every value without the colours or the mouse', () => {
    const open = vi.fn();
    show(
      <>
        <ScoreChart onOpen={open} points={[{ assessmentId: 'a', title: 'First', completedAt: '2026-01-05T10:00:00Z', score: 40 }, { assessmentId: 'b', title: 'Second', completedAt: '2026-06-05T10:00:00Z', score: 72.5 }]} />
        <SeverityChart counts={[{ severity: 'critical', count: 2 }, { severity: 'low', count: 1 }]} to={(s) => `/risks?severity=${s}`} />
        <RiskChart months={[{ month: '2026-01-01', open: 3, closed: 1 }]} />
      </>,
    );
    const point = screen.getByRole('link', { name: /Second.*72.5%/ });
    fireEvent.keyDown(point, { key: 'Enter' });
    expect(open).toHaveBeenCalledWith(expect.objectContaining({ assessmentId: 'b' }));
    expect(screen.getByRole('link', { name: /Critical.*2/ }).getAttribute('href')).toBe('/risks?severity=critical');
  });
});
