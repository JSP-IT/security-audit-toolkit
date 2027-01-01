import { keepPreviousData, useQuery, useQueryClient, type UseQueryResult } from '@tanstack/react-query';
import { useCallback, useState } from 'react';

const Root = '/api/v1/';

/** An answer other than success. The code is stable, and the texts of the user interface are chosen by it. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    message: string,
    readonly fields: Record<string, string> = {},
    /** What belongs to the places of the text, such as the row of a file. */
    readonly values: Record<string, string> = {},
  ) {
    super(message);
  }
}

type Method = 'GET' | 'POST' | 'PUT' | 'DELETE';

async function send(method: Method, path: string, body?: unknown): Promise<Response> {
  let response: Response;
  try {
    response = await fetch(Root + path, {
      method,
      // Other sites cannot send this header, so they cannot change anything with the visitor's session.
      headers: { 'X-Requested-With': 'security-audit-toolkit', ...(body === undefined || body instanceof FormData ? {} : { 'Content-Type': 'application/json' }) },
      body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, 'network', 'The server does not answer.');
  }
  if (!response.ok) {
    const problem = (await response.json().catch(() => ({}))) as { title?: string; code?: string; fields?: Record<string, string>; values?: Record<string, string> };
    throw new ApiError(response.status, problem.code ?? 'error', problem.title ?? response.statusText, problem.fields, problem.values);
  }
  return response;
}

export async function call<T>(method: Method, path: string, body?: unknown): Promise<T> {
  const response = await send(method, path, body);
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/** Fetches a file first, so that an error is shown on the page and not saved as a file. With a body the file is made of what it says. */
export async function download(path: string, body?: unknown): Promise<void> {
  const response = await send(body === undefined ? 'GET' : 'POST', path, body);
  const name = /filename\*=UTF-8''([^;]+)/.exec(response.headers.get('Content-Disposition') ?? '')?.[1];
  const plain = /filename="?([^";]+)"?/.exec(response.headers.get('Content-Disposition') ?? '')?.[1];
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a');
  link.href = url;
  link.download = name ? decodeURIComponent(name) : (plain ?? 'file');
  link.click();
  setTimeout(() => {
    URL.revokeObjectURL(url);
  }, 10_000);
}

export type Query = Record<string, string | number | boolean | null | undefined>;

export function withQuery(path: string, query: Query): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== null && value !== '' && value !== false) search.set(key, String(value));
  }
  return search.size ? `${path}?${search}` : path;
}

export function useApi<T>(path: string | null, keep = false): UseQueryResult<T, ApiError> {
  return useQuery<T, ApiError>({
    queryKey: [path],
    queryFn: () => call<T>('GET', path ?? ''),
    enabled: path !== null,
    // A list keeps its old rows on the screen while the next page or search loads.
    placeholderData: keep ? keepPreviousData : undefined,
  });
}

/** Runs one change at a time, keeps its error for the form, and loads the changed data again. */
export function useChange() {
  const client = useQueryClient();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<ApiError | null>(null);
  const run = useCallback(
    async <T,>(work: () => Promise<T>): Promise<{ value: T } | null> => {
      setBusy(true);
      setError(null);
      try {
        const value = await work();
        await client.invalidateQueries();
        return { value };
      } catch (caught) {
        const problem = caught instanceof ApiError ? caught : new ApiError(0, 'error', String(caught));
        setError(problem);
        if (problem.status === 401 && problem.code === 'signed_out') await client.invalidateQueries({ queryKey: ['me'] });
        return null;
      } finally {
        setBusy(false);
      }
    },
    [client],
  );
  return { run, busy, error, setError };
}
