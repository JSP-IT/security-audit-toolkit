import { useState } from 'react';
import { Link, Navigate, Route, Routes, useNavigate } from 'react-router';
import { call, useApi, useChange, withQuery } from '../api/client';
import type { Created, Info, LinkToken, OrganizationRow, PagedOfAuditRow, PagedOfUserRow, UserRow } from '../api/types';
import { useText } from '../i18n';
import { useMe } from '../session';
import { Alert, Badge, Card, Checkbox, ConfirmDialog, Empty, FormDialog, Icon, Input, List, Loaded, NothingFound, Page, Pager, SearchBox, Select, useFilters, useOptions } from '../ui';
import { AuditList, LinkDialog } from './Settings';

function Organizations() {
  const { t, percent, number, language } = useText();
  const navigate = useNavigate();
  const options = useOptions();
  const query = useApi<OrganizationRow[]>('platform/organizations');
  const [add, setAdd] = useState(false);
  const [remove, setRemove] = useState<OrganizationRow | null>(null);
  const button = (
    <button type="button" className="button primary" onClick={() => { setAdd(true); }}>
      <Icon name="plus" /> {t('organization.new')}
    </button>
  );
  return (
    <Page title={t('nav.organizations')} intro={t('organization.intro')} actions={button}>
      <Loaded query={query}>
        {(rows) =>
          rows.length === 0 ? (
            <Empty icon="building" title={t('organization.none')} action={button}>
              {t('organization.noneText')}
            </Empty>
          ) : (
            <List
              label={t('nav.organizations')}
              rows={rows}
              id={(o) => o.id}
              columns={[
                {
                  label: t('common.name'),
                  render: (o) => (
                    <>
                      {o.isMember ? <Link to={`/o/${o.id}`}>{o.name}</Link> : o.name}
                      <span className="small">{o.industry}</span>
                    </>
                  ),
                },
                { label: t('settings.members'), align: 'right', render: (o) => number(o.members) },
                { label: t('common.score'), align: 'right', render: (o) => percent(o.latestScore) },
                {
                  label: t('nav.assessments'),
                  align: 'right',
                  render: (o) => (
                    <>
                      {number(o.assessments)} {o.overdueAssessments > 0 && <Badge kind="bad">{t('dashboard.overdue', { n: o.overdueAssessments })}</Badge>}
                    </>
                  ),
                },
                {
                  label: t('dashboard.openRisks'),
                  align: 'right',
                  render: (o) => (
                    <>
                      {number(o.openRisks)} {o.criticalRisks > 0 && <Badge kind="bad">{t('dashboard.critical', { n: o.criticalRisks })}</Badge>}
                    </>
                  ),
                },
                {
                  label: t('common.actions'),
                  render: (o) => (
                    <button type="button" className="button small" aria-label={`${t('common.delete')}: ${o.name}`} onClick={() => { setRemove(o); }}>
                      {t('common.delete')}
                    </button>
                  ),
                },
              ]}
            />
          )
        }
      </Loaded>
      {add && (
        <FormDialog
          title={t('organization.new')}
          submit={t('common.create')}
          done={t('organization.created')}
          onClose={() => { setAdd(false); }}
          onSave={(v) => call<Created>('POST', 'platform/organizations', { name: v.text('name'), businessId: v.optional('businessId'), industry: v.optional('industry'), language: v.text('language') })}
          onDone={(created) => void navigate(`/o/${(created as Created).id}`)}
        >
          <Input name="name" label={t('common.name')} maxLength={160} required wide />
          <Input name="businessId" label={t('organization.businessId')} maxLength={40} />
          <Input name="industry" label={t('organization.industry')} maxLength={80} />
          <Select name="language" label={t('organization.language')} hint={t('organization.languageHint')} defaultValue={language} options={options('language', ['fi', 'en'])} required wide />
        </FormDialog>
      )}
      {remove && (
        <ConfirmDialog
          title={t('organization.delete')}
          text={t('organization.deleteText', { name: remove.name })}
          submit={t('common.delete')}
          done={t('common.deleted')}
          onClose={() => { setRemove(null); }}
          onSave={(v) => call('DELETE', withQuery(`platform/organizations/${remove.id}`, { confirm: v.text('confirm') }))}
        >
          <Input name="confirm" label={t('organization.confirm')} autoComplete="off" required wide />
        </ConfirmDialog>
      )}
    </Page>
  );
}

function Users() {
  const { t, time, language, error: text } = useText();
  const me = useMe();
  const options = useOptions();
  const filters = useFilters();
  const query = useApi<PagedOfUserRow>(withQuery('platform/users', { search: filters.get('search'), page: filters.get('page') }), true);
  const organizations = useApi<OrganizationRow[]>('platform/organizations');
  const local = useApi<Info>('info').data?.localLogin;
  const { run, busy, error } = useChange();
  const [dialog, setDialog] = useState<{ kind: 'new' } | { kind: 'edit' | 'join' | 'totp'; user: UserRow } | null>(null);
  const [link, setLink] = useState<string | null>(null);
  const close = () => {
    setDialog(null);
  };
  return (
    <Page
      title={t('nav.users')}
      intro={t('user.intro')}
      actions={
        local && (
          <button type="button" className="button primary" onClick={() => { setDialog({ kind: 'new' }); }}>
            <Icon name="plus" /> {t('user.new')}
          </button>
        )
      }
    >
      {local === false && <p className="about">{t('user.fromProvider')}</p>}
      {error && <Alert>{text(error)}</Alert>}
      <div className="filters">
        <SearchBox filters={filters} label={t('user.search')} />
      </div>
      <Loaded query={query}>
        {(page) =>
          page.items.length === 0 ? (
            <NothingFound filters={filters} />
          ) : (
            <>
              <List
                label={t('nav.users')}
                rows={page.items}
                id={(u) => u.id}
                columns={[
                  {
                    label: t('common.name'),
                    render: (u) => (
                      <>
                        {u.name} {u.isPlatformAdmin && <Badge kind="info">{t('user.platformAdmin')}</Badge>} {u.singleSignOn && <Badge>{t('member.singleSignOn')}</Badge>} {u.pending && <Badge kind="warning">{t('member.pending')}</Badge>} {u.disabled && <Badge kind="bad">{t('member.disabled')}</Badge>}
                        <span className="small">{u.email}</span>
                      </>
                    ),
                  },
                  { label: t('nav.organizations'), render: (u) => u.organizations.join(', ') || '–' },
                  { label: t('member.twoStep'), render: (u) => t(u.totpEnabled ? 'common.yes' : u.singleSignOn ? 'member.twoStepProvider' : 'common.no') },
                  { label: t('member.lastSignIn'), render: (u) => time(u.lastSignInAt) },
                  {
                    label: t('common.actions'),
                    render: (u) => (
                      <span className="buttons">
                        <button type="button" className="button small" aria-label={`${t('user.join')}: ${u.name}`} onClick={() => { setDialog({ kind: 'join', user: u }); }}>
                          {t('user.join')}
                        </button>
                        {u.id !== me.id && (
                          <>
                            <button type="button" className="button small" aria-label={`${t('user.rights')}: ${u.name}`} onClick={() => { setDialog({ kind: 'edit', user: u }); }}>
                              {t('user.rights')}
                            </button>
                            {local && (
                              <button
                                type="button"
                                className="button small"
                                disabled={busy}
                                aria-label={`${t('member.newLink')}: ${u.name}`}
                                onClick={() => void run(() => call<LinkToken>('POST', `platform/users/${u.id}/setup-link`)).then((done) => { setLink(done?.value.token ?? null); })}
                              >
                                {t('member.newLink')}
                              </button>
                            )}
                            {local && u.totpEnabled && (
                              <button type="button" className="button small" aria-label={`${t('user.resetTotp')}: ${u.name}`} onClick={() => { setDialog({ kind: 'totp', user: u }); }}>
                                {t('user.resetTotp')}
                              </button>
                            )}
                          </>
                        )}
                      </span>
                    ),
                  },
                ]}
              />
              <Pager page={page} filters={filters} />
            </>
          )
        }
      </Loaded>
      {dialog?.kind === 'new' && (
        <FormDialog
          title={t('user.new')}
          submit={t('common.create')}
          onClose={close}
          onSave={(v) => call<LinkToken>('POST', 'platform/users', { name: v.text('name'), email: v.text('email'), language: v.text('language'), isPlatformAdmin: v.checked('isPlatformAdmin') })}
          onDone={(done) => { setLink((done as LinkToken).token); }}
        >
          <Input name="name" label={t('common.name')} maxLength={120} required wide />
          <Input name="email" type="email" label={t('common.email')} maxLength={254} required wide />
          <Select name="language" label={t('common.language')} defaultValue={language} options={options('language', ['fi', 'en'])} required />
          <Checkbox name="isPlatformAdmin" label={t('user.platformAdmin')} hint={t('user.platformAdminHint')} />
        </FormDialog>
      )}
      {dialog?.kind === 'edit' && (
        <FormDialog title={t('user.rights')} submit={t('common.save')} done={t('common.saved')} onClose={close} onSave={(v) => call('PUT', `platform/users/${dialog.user.id}`, { disabled: v.checked('disabled'), isPlatformAdmin: v.checked('isPlatformAdmin') })}>
          <p className="wide">{dialog.user.name}</p>
          {dialog.user.singleSignOn && <div className="wide"><Alert kind="info">{t('user.rightFromProvider')}</Alert></div>}
          <Checkbox name="isPlatformAdmin" label={t('user.platformAdmin')} hint={t('user.platformAdminHint')} defaultChecked={dialog.user.isPlatformAdmin} />
          <Checkbox name="disabled" label={t('user.disabled')} hint={t('user.disabledHint')} defaultChecked={dialog.user.disabled} />
        </FormDialog>
      )}
      {dialog?.kind === 'join' && (
        <FormDialog title={t('user.join')} submit={t('common.save')} done={t('common.saved')} onClose={close} onSave={(v) => call('POST', `platform/organizations/${v.text('organization')}/members`, { userId: dialog.user.id, role: v.text('role') })}>
          <p className="wide">{dialog.user.name}</p>
          <Select name="organization" label={t('nav.organization')} options={(organizations.data ?? []).map((o) => ({ value: o.id, label: o.name }))} required wide />
          <Select name="role" label={t('member.role')} options={options('role', ['viewer', 'contributor', 'auditor', 'orgAdmin'])} defaultValue="viewer" required wide />
        </FormDialog>
      )}
      {dialog?.kind === 'totp' && <ConfirmDialog title={t('user.resetTotp')} text={t('user.resetTotpText', { name: dialog.user.name })} submit={t('user.resetTotp')} done={t('common.saved')} onClose={close} onSave={() => call('POST', `platform/users/${dialog.user.id}/reset-totp`)} />}
      {link && <LinkDialog token={link} onClose={() => { setLink(null); }} />}
    </Page>
  );
}

function PlatformAudit() {
  const { t } = useText();
  const filters = useFilters();
  const query = useApi<PagedOfAuditRow>(withQuery('platform/audit', { page: filters.get('page') }), true);
  return (
    <Page title={t('nav.platformAudit')} intro={t('audit.platformIntro')}>
      <Card>
        <Loaded query={query}>
          {(page) => (
            <>
              <AuditList page={page} />
              <Pager page={page} filters={filters} />
            </>
          )}
        </Loaded>
      </Card>
    </Page>
  );
}

export default function Platform() {
  const me = useMe();
  if (!me.isPlatformAdmin) return <Navigate to="/" replace />;
  return (
    <Routes>
      <Route index element={<Organizations />} />
      <Route path="users" element={<Users />} />
      <Route path="audit" element={<PlatformAudit />} />
      <Route path="*" element={<Navigate to="/platform" replace />} />
    </Routes>
  );
}
