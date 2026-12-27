import { useMemo, useState } from 'react';
import { encode } from 'uqr';
import { call, useApi, useChange } from '../api/client';
import type { Info, RecoveryCodes, SessionInfo, TotpStart } from '../api/types';
import { useSetLanguage, useText, type Language } from '../i18n';
import { useMe } from '../session';
import { setTheme, useTheme, type Theme } from '../theme';
import { Alert, Badge, Card, Form, FormDialog, Input, Loaded, Page, Select, useOptions, useToast } from '../ui';

function Profile() {
  const { t } = useText();
  const me = useMe();
  const options = useOptions();
  const toast = useToast();
  const setLanguage = useSetLanguage();
  const theme = useTheme();
  const { run, busy, error } = useChange();
  return (
    <Card title={t('account.profile')}>
      <Form
        error={error}
        onSubmit={(v) => {
          const language = v.text('language') as Language;
          void run(async () => {
            await call('PUT', 'me', { name: me.singleSignOn ? undefined : v.text('name'), language });
            setLanguage(language);
            setTheme(v.text('theme') as Theme);
          }).then((done) => {
            if (done) toast(t('common.saved'));
          });
        }}
      >
        <Input key={`name ${me.singleSignOn ? me.name : ''}`} name="name" label={t('common.name')} hint={me.singleSignOn ? t('account.fromProvider') : undefined} defaultValue={me.name} autoComplete="name" maxLength={120} readOnly={me.singleSignOn} required />
        <Input name="email" label={t('common.email')} defaultValue={me.email} readOnly required />
        {/* The keys take in a choice that was made in another application, and leave the name as it is being written. */}
        <Select key={`language ${me.language}`} name="language" label={t('common.language')} defaultValue={me.language} options={options('language', ['fi', 'en'])} required />
        <Select key={`theme ${theme}`} name="theme" label={t('theme.label')} defaultValue={theme} options={options('theme', ['system', 'light', 'dark'])} required />
        <div className="buttons wide">
          <button type="submit" className="button primary" disabled={busy}>
            {t('common.save')}
          </button>
        </div>
      </Form>
    </Card>
  );
}

function Password() {
  const { t } = useText();
  const toast = useToast();
  const { run, busy, error } = useChange();
  const [version, setVersion] = useState(0);
  return (
    <Card title={t('account.password')}>
      <Form
        key={version}
        error={error}
        onSubmit={(v) => {
          void run(() => call('PUT', 'me/password', { current: v.data.get('current'), password: v.data.get('password') })).then((done) => {
            if (!done) return;
            setVersion(version + 1);
            toast(t('account.passwordChanged'));
          });
        }}
      >
        <Input name="current" type="password" label={t('account.currentPassword')} autoComplete="current-password" required />
        <Input name="password" type="password" label={t('entrance.newPassword')} hint={t('entrance.passwordHint')} autoComplete="new-password" minLength={12} maxLength={200} required />
        <div className="buttons wide">
          <button type="submit" className="button primary" disabled={busy}>
            {t('account.changePassword')}
          </button>
        </div>
      </Form>
    </Card>
  );
}

function QrCode({ text }: { text: string }) {
  const { t } = useText();
  const code = useMemo(() => encode(text, { border: 3 }), [text]);
  const path = code.data.flatMap((row, y) => row.map((dark, x) => (dark ? `M${x} ${y}h1v1h-1z` : ''))).join('');
  return (
    <svg className="qr" viewBox={`0 0 ${code.size} ${code.size}`} role="img" aria-label={t('account.qr')} shapeRendering="crispEdges">
      <rect width={code.size} height={code.size} fill="#fff" />
      <path d={path} fill="#000" />
    </svg>
  );
}

function TwoStep() {
  const { t, error: text } = useText();
  const me = useMe();
  const toast = useToast();
  const { run, busy, error } = useChange();
  const [start, setStart] = useState<TotpStart | null>(null);
  const [codes, setCodes] = useState<string[] | null>(null);
  const [off, setOff] = useState(false);
  const fields = (
    <>
      <Input name="password" type="password" label={t('signIn.password')} autoComplete="current-password" required />
      <Input name="code" label={t('signIn.code')} autoComplete="one-time-code" required />
    </>
  );
  return (
    <Card title={t('account.twoStep')}>
      <p>
        {me.totpEnabled ? <Badge kind="good">{t('account.on')}</Badge> : <Badge>{t('account.off')}</Badge>} {t('account.twoStepText')}
      </p>
      {codes && (
        <Alert kind="success">
          <strong>{t('account.recovery')}</strong>
          <p>{t('account.recoveryText')}</p>
          <pre>{codes.join('\n')}</pre>
        </Alert>
      )}
      {!me.totpEnabled && !start && (
        <>
          {error && <Alert>{text(error)}</Alert>}
          <button type="button" className="button" disabled={busy} onClick={() => void run(() => call<TotpStart>('POST', 'me/totp')).then((done) => { if (done) setStart(done.value); })}>
            {t('account.turnOn')}
          </button>
        </>
      )}
      {!me.totpEnabled && start && (
        <Form
          error={error}
          onSubmit={(v) => {
            void run(() => call<RecoveryCodes>('POST', 'me/totp/enable', { password: v.data.get('password'), code: v.text('code') })).then((done) => {
              if (!done) return;
              setStart(null);
              setCodes(done.value.codes);
            });
          }}
        >
          <div className="wide qr-row">
            <QrCode text={start.uri} />
            <div>
              <p>{t('account.scan')}</p>
              <code className="secret">{start.secret}</code>
            </div>
          </div>
          {fields}
          <div className="buttons wide">
            <button type="submit" className="button primary" disabled={busy}>
              {t('account.turnOn')}
            </button>
          </div>
        </Form>
      )}
      {me.totpEnabled && (
        <button type="button" className="button" onClick={() => { setOff(true); }}>
          {t('account.turnOff')}
        </button>
      )}
      {off && (
        <FormDialog
          danger
          title={t('account.turnOff')}
          submit={t('account.turnOff')}
          onClose={() => { setOff(false); }}
          onSave={(v) => call('POST', 'me/totp/disable', { password: v.data.get('password'), code: v.text('code') })}
          onDone={() => {
            setCodes(null);
            toast(t('common.saved'));
          }}
        >
          {fields}
        </FormDialog>
      )}
    </Card>
  );
}

function Sessions() {
  const { t, time, error: text } = useText();
  const query = useApi<SessionInfo[]>('me/sessions');
  const toast = useToast();
  const { run, busy, error } = useChange();
  return (
    <Card title={t('account.sessions')}>
      {error && <Alert>{text(error)}</Alert>}
      <Loaded query={query}>
        {(sessions) => (
          <>
            <ul className="rows">
              {sessions.map((s) => (
                <li key={s.id}>
                  <div>
                    {s.userAgent ?? '–'} {s.current && <Badge kind="good">{t('account.thisSession')}</Badge>}
                    <span className="small">{t('account.sessionTimes', { created: time(s.createdAt), seen: time(s.lastSeenAt) })}</span>
                  </div>
                </li>
              ))}
            </ul>
            {sessions.length > 1 && (
              <button type="button" className="button" disabled={busy} onClick={() => void run(() => call('DELETE', 'me/sessions')).then((done) => { if (done) toast(t('account.othersEnded')); })}>
                {t('account.endOthers')}
              </button>
            )}
          </>
        )}
      </Loaded>
    </Card>
  );
}

export default function Account() {
  const { t } = useText();
  const me = useMe();
  const info = useApi<Info>('info');
  const password = me.hasPassword && info.data?.localLogin;
  return (
    <Page title={t('account.title')}>
      <div className="grid">
        <Profile />
        {password && <Password />}
        {password && <TwoStep />}
        <Sessions />
      </div>
    </Page>
  );
}
