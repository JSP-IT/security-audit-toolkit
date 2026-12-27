import type { UseQueryResult } from '@tanstack/react-query';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link, NavLink, useSearchParams } from 'react-router';
import type { ApiError } from '../api/client';
import type { Person, Severity } from '../api/types';
import { useText, type Key } from '../i18n';
import { Alert } from './form';
import { Icon, type IconName } from './icons';

export * from './dialog';
export * from './form';
export * from './icons';
export * from './toast';

export function Page({ title, actions, back, children, intro }: { title: string; actions?: ReactNode; back?: { to: string; label: string }; children: ReactNode; intro?: ReactNode }) {
  const { t } = useText();
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    document.title = `${title} – ${t('app.name')}`;
  }, [title, t]);
  return (
    <>
      <header className="page-header">
        <div>
          {back && (
            <Link className="back" to={back.to}>
              ← {back.label}
            </Link>
          )}
          <h1 ref={heading}>{title}</h1>
          {intro && <div className="intro">{intro}</div>}
        </div>
        {actions && <div className="buttons">{actions}</div>}
      </header>
      {children}
    </>
  );
}

/** Shows the data when it is there, and otherwise what is happening. */
export function Loaded<T>({ query, children }: { query: UseQueryResult<T, ApiError>; children: (data: T) => ReactNode }) {
  const { t, error } = useText();
  if (query.data !== undefined) return children(query.data);
  if (query.error) {
    return (
      <Alert>
        {error(query.error)}{' '}
        <button type="button" className="link" onClick={() => void query.refetch()}>
          {t('common.retry')}
        </button>
      </Alert>
    );
  }
  return (
    <p className="loading" role="status">
      {t('common.loading')}
    </p>
  );
}

export function Empty({ icon, title, children, action }: { icon: IconName; title: string; children?: ReactNode; action?: ReactNode }) {
  return (
    <div className="empty">
      <Icon name={icon} size={36} />
      <h2>{title}</h2>
      {children && <p>{children}</p>}
      {action}
    </div>
  );
}

export function Card({ title, children, actions, className = '' }: { title?: ReactNode; children: ReactNode; actions?: ReactNode; className?: string }) {
  return (
    <section className={`card ${className}`}>
      {(title ?? actions) && (
        <header className="card-header">
          {title && <h2>{title}</h2>}
          {actions && <div className="buttons">{actions}</div>}
        </header>
      )}
      {children}
    </section>
  );
}

/** Severity is always told with a text and an icon too, never with the colour alone. */
export function SeverityBadge({ value }: { value: Severity }) {
  const { tk } = useText();
  return (
    <span className={`badge severity ${value}`}>
      <Icon name={value} size={14} /> {tk('severity', value)}
    </span>
  );
}

export function Badge({ kind = 'neutral', children }: { kind?: 'neutral' | 'good' | 'warning' | 'bad' | 'info'; children: ReactNode }) {
  return <span className={`badge ${kind}`}>{children}</span>;
}

export function Due({ date, overdue }: { date: string | null; overdue: boolean }) {
  const { t, date: format } = useText();
  if (!date) return <>–</>;
  return overdue ? (
    <span className="overdue">
      <Icon name="risk" size={14} /> {format(date)} <span className="small">{t('common.overdue')}</span>
    </span>
  ) : (
    <>{format(date)}</>
  );
}

export function PersonName({ person }: { person: Person | null }) {
  return <>{person?.name ?? '–'}</>;
}

export function Tabs({ items }: { items: { to: string; label: string; end?: boolean }[] }) {
  return (
    <nav className="tabs">
      {items.map((item) => (
        <NavLink key={item.to} to={item.to} end={item.end}>
          {item.label}
        </NavLink>
      ))}
    </nav>
  );
}

/** Filters and the page number live in the address, so that a view can be reloaded, bookmarked and shared. */
export function useFilters() {
  const [params, setParams] = useSearchParams();
  const set = (changes: Record<string, string | null>) => {
    setParams(
      (old) => {
        const next = new URLSearchParams(old);
        if (!('page' in changes)) next.delete('page');
        for (const [key, value] of Object.entries(changes)) {
          if (value) next.set(key, value);
          else next.delete(key);
        }
        return next;
      },
      { replace: true },
    );
  };
  return { get: (name: string) => params.get(name) ?? '', set, any: [...params.keys()].some((key) => !['page', 'sort', 'descending', 'view', 'new'].includes(key)) };
}

export type Filters = ReturnType<typeof useFilters>;

export function SearchBox({ filters, label }: { filters: Filters; label: string }) {
  const [text, setText] = useState(filters.get('search'));
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined);
  return (
    <div className="search">
      <Icon name="search" />
      <input
        type="search"
        value={text}
        placeholder={label}
        aria-label={label}
        maxLength={100}
        onChange={(event) => {
          const value = event.target.value;
          setText(value);
          clearTimeout(timer.current);
          timer.current = setTimeout(() => {
            filters.set({ search: value.trim() });
          }, 300);
        }}
      />
    </div>
  );
}

export function FilterSelect({ filters, name, label, options }: { filters: Filters; name: string; label: string; options: { value: string; label: string }[] }) {
  return (
    <select aria-label={label} value={filters.get(name)} onChange={(event) => { filters.set({ [name]: event.target.value }); }}>
      <option value="">{label}</option>
      {options.map((o) => (
        <option key={o.value} value={o.value}>
          {o.label}
        </option>
      ))}
    </select>
  );
}

export function FilterCheck({ filters, name, label }: { filters: Filters; name: string; label: string }) {
  return (
    <label className="filter-check">
      <input type="checkbox" checked={filters.get(name) === 'true'} onChange={(event) => { filters.set({ [name]: event.target.checked ? 'true' : null }); }} />
      {label}
    </label>
  );
}

export interface Column<T> {
  label: string;
  /** The name that the server sorts by. */
  sort?: string;
  /** The first direction when the header is pressed. */
  down?: boolean;
  align?: 'right';
  render: (row: T) => ReactNode;
}

interface ListProps<T> {
  rows: T[];
  columns: Column<T>[];
  id: (row: T) => string;
  label: string;
  filters?: Filters;
  /** What the server uses when nothing is chosen. */
  defaultSort?: { sort: string; down: boolean };
}

/** A table that turns into cards on a narrow screen: each cell carries the name of its column. */
export function List<T>({ rows, columns, id, label, filters, defaultSort }: ListProps<T>) {
  const sort = filters?.get('sort') || defaultSort?.sort;
  const down = filters?.get('sort') ? filters.get('descending') === 'true' : (defaultSort?.down ?? false);
  return (
    <div className="table-frame">
      <table className="list" aria-label={label}>
        <thead>
          <tr>
            {columns.map((c) => (
              <th key={c.label} scope="col" className={c.align} aria-sort={c.sort && c.sort === sort ? (down ? 'descending' : 'ascending') : undefined}>
                {c.sort && filters ? (
                  <button type="button" onClick={() => { filters.set({ sort: c.sort ?? null, descending: String(c.sort === sort ? !down : (c.down ?? false)) }); }}>
                    {c.label}
                    {c.sort === sort && <Icon name={down ? 'down' : 'up'} size={14} />}
                  </button>
                ) : (
                  c.label
                )}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={id(row)}>
              {columns.map((c) => (
                <td key={c.label} data-label={c.label} className={c.align}>
                  {c.render(row)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export function Pager({ page, filters }: { page: { total: number; page: number; pageSize: number }; filters: Filters }) {
  const { t } = useText();
  const last = Math.max(1, Math.ceil(page.total / page.pageSize));
  return (
    <div className="pager">
      <span>{t('common.total', { n: page.total })}</span>
      {last > 1 && (
        <span className="buttons">
          <button type="button" className="button small" disabled={page.page <= 1} onClick={() => { filters.set({ page: String(page.page - 1) }); }}>
            {t('common.previous')}
          </button>
          <span>
            {page.page} / {last}
          </span>
          <button type="button" className="button small" disabled={page.page >= last} onClick={() => { filters.set({ page: String(page.page + 1) }); }}>
            {t('common.next')}
          </button>
        </span>
      )}
    </div>
  );
}

export function NothingFound({ filters }: { filters: Filters }) {
  const { t } = useText();
  const [, setParams] = useSearchParams();
  return (
    <Empty
      icon="search"
      title={t('common.nothingFound')}
      action={
        filters.any && (
          <button type="button" className="button" onClick={() => { setParams({}); }}>
            {t('common.clearFilters')}
          </button>
        )
      }
    />
  );
}

/** A key for each value of a server enumeration, as options of a list. */
export function useOptions() {
  const { tk } = useText();
  return (prefix: string, values: readonly string[]) => values.map((value) => ({ value, label: tk(prefix, value) }));
}

export function CopyBox({ value, label }: { value: string; label: Key }) {
  const { t } = useText();
  const [copied, setCopied] = useState(false);
  return (
    <div className="copy-box">
      <input readOnly value={value} aria-label={t(label)} onFocus={(event) => { event.target.select(); }} />
      {/* Without https the browser gives no clipboard, and the text is copied by hand. */}
      {window.isSecureContext && (
        <button
          type="button"
          className="button"
          onClick={() => {
            void navigator.clipboard.writeText(value).then(() => { setCopied(true); });
          }}
        >
          {t(copied ? 'common.copied' : 'common.copy')}
        </button>
      )}
    </div>
  );
}
