import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link, NavLink, useLocation, useNavigate } from 'react-router';
import { call, useApi } from './api/client';
import type { Info, SignOutAnswer } from './api/types';
import { useText, type Key } from './i18n';
import { can, useMe } from './session';
import { leave } from './singleSignOn';
import { setTheme, useTheme } from './theme';
import { Icon, type IconName } from './ui';

const Pages: { path: string; icon: IconName; label: Key }[] = [
  { path: '', icon: 'dashboard', label: 'nav.dashboard' },
  { path: 'assessments', icon: 'assessment', label: 'nav.assessments' },
  { path: 'evidence', icon: 'evidence', label: 'nav.evidence' },
  { path: 'imports', icon: 'import', label: 'nav.imports' },
  { path: 'risks', icon: 'risk', label: 'nav.risks' },
  { path: 'actions', icon: 'action', label: 'nav.actions' },
  { path: 'reports', icon: 'report', label: 'nav.reports' },
  { path: 'templates', icon: 'template', label: 'nav.templates' },
  { path: 'settings', icon: 'settings', label: 'nav.settings' },
];

function ThemeButton() {
  const { t } = useText();
  const current = useTheme();
  const dark = current === 'dark' || (current === 'system' && matchMedia('(prefers-color-scheme: dark)').matches);
  return (
    <button
      type="button"
      className="icon-button"
      aria-label={t(dark ? 'theme.toLight' : 'theme.toDark')}
      onClick={() => {
        setTheme(dark ? 'light' : 'dark');
      }}
    >
      <Icon name={dark ? 'sun' : 'moon'} />
    </button>
  );
}

export function Layout({ children }: { children: ReactNode }) {
  const me = useMe();
  const { t, tk } = useText();
  const info = useApi<Info>('info');
  const client = useQueryClient();
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const [open, setOpen] = useState(false);
  const main = useRef<HTMLElement>(null);
  const first = useRef(true);
  const inAddress = /^\/o\/([^/]+)/.exec(pathname)?.[1];
  const remembered = localStorage.getItem('organization');
  const org = me.organizations.find((o) => o.id === inAddress) ?? me.organizations.find((o) => o.id === remembered) ?? me.organizations[0];

  useEffect(() => {
    if (inAddress) localStorage.setItem('organization', inAddress);
  }, [inAddress]);
  useEffect(() => {
    // On a new page the focus moves to its beginning, as it does when the browser loads a page.
    if (first.current) first.current = false;
    else main.current?.focus();
    window.scrollTo(0, 0);
  }, [pathname]);
  const close = () => {
    setOpen(false);
  };

  return (
    <div className={open ? 'frame open' : 'frame'}>
      <a className="skip" href="#main">
        {t('nav.skip')}
      </a>
      <aside className="side" id="side">
        <Link to="/" className="brand" onClick={close}>
          <img src="/favicon.svg" alt="" width="28" height="28" /> {t('app.name')}
        </Link>
        {me.organizations.length > 0 && (
          <div className="org-select">
            <label htmlFor="organization">{t('nav.organization')}</label>
            <select
              id="organization"
              value={org?.id}
              onChange={(event) => {
                localStorage.setItem('organization', event.target.value);
                void navigate(`/o/${event.target.value}`);
                close();
              }}
            >
              {me.organizations.map((o) => (
                <option key={o.id} value={o.id}>
                  {o.name}
                </option>
              ))}
            </select>
            {org && <span className="small">{tk('role', org.role)}</span>}
          </div>
        )}
        <nav aria-label={t('nav.main')}>
          {org &&
            Pages.filter((page) => page.path !== 'settings' || can(org.role, 'audit')).map((page) => (
              <NavLink key={page.path} to={`/o/${org.id}${page.path && `/${page.path}`}`} end={page.path === ''} onClick={close}>
                <Icon name={page.icon} /> {t(page.label)}
              </NavLink>
            ))}
          {me.isPlatformAdmin && (
            <>
              <h2>{t('nav.platform')}</h2>
              <NavLink to="/platform" end onClick={close}>
                <Icon name="building" /> {t('nav.organizations')}
              </NavLink>
              <NavLink to="/platform/users" onClick={close}>
                <Icon name="users" /> {t('nav.users')}
              </NavLink>
              <NavLink to="/platform/audit" onClick={close}>
                <Icon name="evidence" /> {t('nav.platformAudit')}
              </NavLink>
            </>
          )}
        </nav>
        <p className="small version">{info.data && t('nav.version', { version: info.data.version })}</p>
      </aside>
      <button type="button" className="curtain" aria-label={t('nav.closeMenu')} tabIndex={open ? 0 : -1} onClick={close} />
      <div className="body">
        <header className="top">
          <button type="button" className="icon-button menu" aria-label={t('nav.openMenu')} aria-expanded={open} aria-controls="side" onClick={() => { setOpen(!open); }}>
            <Icon name="menu" />
          </button>
          {info.data?.demo && <span className="badge info">{t('nav.demo')}</span>}
          <span className="grow" />
          <ThemeButton />
          <NavLink to="/account" className="account" onClick={close}>
            <Icon name="user" /> <span>{me.name}</span>
          </NavLink>
          <button
            type="button"
            className="icon-button"
            aria-label={t('nav.signOut')}
            title={t('nav.signOut')}
            onClick={() => {
              void call<SignOutAnswer>('POST', 'me/sign-out').then((answer) => answer.redirect, () => null).then((redirect) => {
                client.clear();
                if (redirect) {
                  leave(redirect);
                  return;
                }
                void navigate('/');
                window.location.reload();
              });
            }}
          >
            <Icon name="signout" />
          </button>
        </header>
        <main id="main" ref={main} tabIndex={-1}>
          {children}
        </main>
      </div>
    </div>
  );
}
