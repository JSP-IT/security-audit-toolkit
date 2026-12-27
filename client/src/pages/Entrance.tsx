import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState, type ReactNode } from 'react';
import { useNavigate } from 'react-router';
import { ApiError, call, useChange } from '../api/client';
import type { AutomaticSignIn, Info, LinkInfo, SignInAnswer } from '../api/types';
import { useSetLanguage, useText } from '../i18n';
import { leave, signInAddress } from '../singleSignOn';
import { Alert, Form, Input } from '../ui';

function Entrance({ title, intro, children }: { title: string; intro?: ReactNode; children: ReactNode }) {
  const { t, language } = useText();
  const setLanguage = useSetLanguage();
  useEffect(() => {
    document.title = `${title} – ${t('app.name')}`;
  }, [title, t]);
  return (
    <main className="entrance">
      <div className="card">
        <p className="brand">
          <img src="/favicon.svg" alt="" width="36" height="36" /> {t('app.name')}
        </p>
        <h1>{title}</h1>
        {intro && <p className="intro">{intro}</p>}
        {children}
      </div>
      <button type="button" className="link" lang={language === 'fi' ? 'en' : 'fi'} onClick={() => { setLanguage(language === 'fi' ? 'en' : 'fi'); }}>
        {language === 'fi' ? 'In English' : 'Suomeksi'}
      </button>
    </main>
  );
}

function NewPassword() {
  const { t } = useText();
  return <Input name="password" type="password" label={t('entrance.newPassword')} hint={t('entrance.passwordHint')} autoComplete="new-password" minLength={12} maxLength={200} required />;
}

/** The button to the provider, and what went wrong there. */
function SingleSignOn({ info, notice }: { info: Info; notice: string | null }) {
  const { t, language, error } = useText();
  if (!info.singleSignOn) return null;
  return (
    <>
      {notice && <Alert>{error(new ApiError(0, notice, ''))}</Alert>}
      <a className={info.localLogin ? 'button' : 'button primary'} href={signInAddress(language)}>
        {info.singleSignOn.name ? t('signIn.with', { name: info.singleSignOn.name }) : t('signIn.single')}
      </a>
      {info.localLogin && <p className="or">{t('signIn.or')}</p>}
    </>
  );
}

export function Setup({ info, notice }: { info: Info; notice: string | null }) {
  const { t, language } = useText();
  const { run, busy, error } = useChange();
  return (
    <Entrance title={t('setup.title')} intro={t('setup.intro')}>
      <SingleSignOn info={info} notice={notice} />
      <Form
        error={error}
        onSubmit={(v) => void run(() => call('POST', 'setup', { code: v.text('code'), name: v.text('name'), email: v.text('email'), password: v.data.get('password'), language }))}
      >
        <Input name="code" label={t('setup.code')} hint={t('setup.codeHint')} autoComplete="off" required />
        <Input name="name" label={t('common.name')} autoComplete="name" maxLength={120} required />
        <Input name="email" type="email" label={t('common.email')} autoComplete="username" required />
        <NewPassword />
        <button type="submit" className="button primary" disabled={busy}>
          {t('setup.submit')}
        </button>
      </Form>
    </Entrance>
  );
}

export function SignIn({ info, notice }: { info: Info; notice: string | null }) {
  const { t, language } = useText();
  // The server tells whether to go straight to the provider. It says so once a minute, and not after signing out or with a message to read.
  const automatic = useQuery({
    queryKey: ['sign-in/automatic'],
    queryFn: () => call<AutomaticSignIn>('POST', 'sign-in/automatic'),
    enabled: info.singleSignOn !== null && !notice,
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  });
  const redirect = automatic.data?.redirect ?? false;
  useEffect(() => {
    if (redirect) leave(signInAddress(language));
  }, [redirect, language]);
  if (automatic.isLoading || redirect) return <p className="loading">{t('common.loading')}</p>;
  return (
    <Entrance title={t('signIn.title')}>
      {automatic.data?.signedOut && <Alert kind="success">{t('signIn.signedOut')}</Alert>}
      <SingleSignOn info={info} notice={notice} />
      {info.localLogin && <PasswordSignIn info={info} />}
    </Entrance>
  );
}

function PasswordSignIn({ info }: { info: Info }) {
  const { t } = useText();
  const { run, busy, error, setError } = useChange();
  const [needsCode, setNeedsCode] = useState(false);
  return (
    <>
      {info.demo && <Alert kind="info">{t('signIn.demo')}</Alert>}
      <Form
        error={error}
        onSubmit={(v) => {
          void run(() => call<SignInAnswer>('POST', 'sign-in', { email: v.text('email'), password: v.data.get('password'), code: v.optional('code') })).then((answer) => {
            if (answer?.value.needsCode) {
              setNeedsCode(true);
              setError(null);
            }
          });
        }}
      >
        <Input name="email" type="email" label={t('common.email')} autoComplete="username" required />
        <Input name="password" type="password" label={t('signIn.password')} autoComplete="current-password" required />
        {/* The code field appears where the person looks next, so the focus belongs there. */}
        {/* eslint-disable-next-line jsx-a11y/no-autofocus */}
        {needsCode && <Input name="code" label={t('signIn.code')} hint={t('signIn.codeHint')} autoComplete="one-time-code" inputMode="text" autoFocus required />}
        <button type="submit" className="button primary" disabled={busy}>
          {t('signIn.submit')}
        </button>
      </Form>
      <p className="hint">{t('signIn.forgotten')}</p>
    </>
  );
}

/** The token comes after the # sign, which the browser does not send to the server, so it is not left in any log. */
export function SetPassword() {
  const { t, error: text } = useText();
  const client = useQueryClient();
  const navigate = useNavigate();
  const [token] = useState(() => window.location.hash.slice(1));
  const [person, setPerson] = useState<LinkInfo | null>(null);
  const [gone, setGone] = useState<ApiError | null>(null);
  const { run, busy, error } = useChange();
  useEffect(() => {
    call<LinkInfo>('POST', 'setup-links/check', { token }).then(setPerson, setGone);
  }, [token]);
  if (gone) {
    return (
      <Entrance title={t('link.title')}>
        <Alert>{text(gone)}</Alert>
        <a className="button" href="/">
          {t('link.toSignIn')}
        </a>
      </Entrance>
    );
  }
  if (!person) return null;
  return (
    <Entrance title={t('link.title')} intro={t('link.intro', { name: person.name })}>
      <Form
        error={error}
        onSubmit={(v) => {
          void run(() => call('POST', 'setup-links/use', { token, password: v.data.get('password') })).then((result) => {
            if (!result) return;
            client.clear();
            void navigate('/', { replace: true });
          });
        }}
      >
        <Input name="email" type="email" label={t('common.email')} defaultValue={person.email} autoComplete="username" readOnly required />
        <NewPassword />
        <button type="submit" className="button primary" disabled={busy}>
          {t('link.submit')}
        </button>
      </Form>
    </Entrance>
  );
}
