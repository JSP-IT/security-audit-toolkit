import { useState } from 'react';
import { Navigate, Route, Routes } from 'react-router';
import { call, useApi, useChange, withQuery } from '../api/client';
import type { CategoryView, Info, LinkToken, MemberView, NewToken, OrganizationView, OrgSettings, PagedOfAuditRow, TokenView } from '../api/types';
import { useText } from '../i18n';
import { useMe, useOrg } from '../session';
import { Alert, Badge, Card, Checkbox, ConfirmDialog, CopyBox, Dialog, Empty, Form, FormDialog, Icon, Input, List, Loaded, NothingFound, Page, Pager, SearchBox, Select, SeverityBadge, Tabs, TextArea, useFilters, useOptions, useToast, type Values } from '../ui';
import { Webhooks } from './Webhooks';

const Roles = ['viewer', 'contributor', 'auditor', 'orgAdmin'] as const;

/** Saves a part of the organisation's settings and keeps the rest as it is. */
function useSaveOrganization(data: OrganizationView) {
  const org = useOrg();
  const toast = useToast();
  const { t } = useText();
  const { run, busy, error } = useChange();
  const save = (settings: Partial<OrgSettings>, rest: { name?: string; businessId?: string | null; industry?: string | null } = {}) =>
    void run(() => call('PUT', org.api(), { name: data.name, businessId: data.businessId, industry: data.industry, ...rest, settings: { ...data.settings, ...settings } })).then((done) => {
      if (done) toast(t('common.saved'));
    });
  return { save, busy, error };
}

function SaveButton({ busy }: { busy: boolean }) {
  const { t } = useText();
  return (
    <div className="buttons wide">
      <button type="submit" className="button primary" disabled={busy}>
        {t('common.save')}
      </button>
    </div>
  );
}

function General({ data }: { data: OrganizationView }) {
  const { t, tk } = useText();
  const { save, busy, error } = useSaveOrganization(data);
  return (
    <Card title={t('settings.general')}>
      <Form error={error} onSubmit={(v) => { save({}, { name: v.text('name'), businessId: v.optional('businessId'), industry: v.optional('industry') }); }}>
        <Input name="name" label={t('common.name')} defaultValue={data.name} maxLength={160} required wide />
        <Input name="businessId" label={t('organization.businessId')} defaultValue={data.businessId ?? ''} maxLength={40} />
        <Input name="industry" label={t('organization.industry')} defaultValue={data.industry ?? ''} maxLength={80} />
        <p className="hint wide">{t('settings.contentLanguage', { language: tk('language', data.language) })}</p>
        <SaveButton busy={busy} />
      </Form>
    </Card>
  );
}

function Classification({ data }: { data: OrganizationView }) {
  const { t, tk } = useText();
  const { save, busy, error } = useSaveOrganization(data);
  const s = data.settings;
  const steps = [1, 2, 3, 4, 5];
  const names = (v: Values, prefix: string) => {
    const list = steps.map((n) => v.text(`${prefix}${n}`));
    // Without any own name the built-in names are used, in each person's own language.
    return list.every((name, i) => name === tk(prefix, String(i + 1))) ? [] : list;
  };
  return (
    <Card title={t('settings.classification')}>
      <Form
        error={error}
        onSubmit={(v) => { save({ mediumFrom: v.number('mediumFrom'), highFrom: v.number('highFrom'), criticalFrom: v.number('criticalFrom'), likelihoodNames: names(v, 'likelihood'), impactNames: names(v, 'impact'), separateVerifier: v.checked('separateVerifier') }); }}
      >
        <p className="hint wide">{t('settings.classificationHint')}</p>
        <Input name="mediumFrom" type="number" min={2} max={23} label={<><SeverityBadge value="medium" /> {t('settings.from')}</>} defaultValue={s.mediumFrom} required />
        <Input name="highFrom" type="number" min={3} max={24} label={<><SeverityBadge value="high" /> {t('settings.from')}</>} defaultValue={s.highFrom} required />
        <Input name="criticalFrom" type="number" min={4} max={25} label={<><SeverityBadge value="critical" /> {t('settings.from')}</>} defaultValue={s.criticalFrom} required />
        <fieldset className="wide columns">
          <legend>{t('settings.likelihoodNames')}</legend>
          {steps.map((n) => (
            <Input key={n} name={`likelihood${n}`} label={String(n)} defaultValue={s.likelihoodNames?.[n - 1] ?? tk('likelihood', String(n))} maxLength={40} required />
          ))}
        </fieldset>
        <fieldset className="wide columns">
          <legend>{t('settings.impactNames')}</legend>
          {steps.map((n) => (
            <Input key={n} name={`impact${n}`} label={String(n)} defaultValue={s.impactNames?.[n - 1] ?? tk('impact', String(n))} maxLength={40} required />
          ))}
        </fieldset>
        <Checkbox name="separateVerifier" label={t('settings.separateVerifier')} hint={t('settings.separateVerifierHint')} defaultChecked={s.separateVerifier} />
        <SaveButton busy={busy} />
      </Form>
    </Card>
  );
}

function Privacy({ data }: { data: OrganizationView }) {
  const { t } = useText();
  const { save, busy, error } = useSaveOrganization(data);
  const s = data.settings;
  return (
    <Card title={t('settings.privacy')}>
      <Form
        error={error}
        onSubmit={(v) => {
          save({
            assessmentRetentionMonths: v.optionalNumber('assessmentRetentionMonths'),
            evidenceRetentionDays: v.optionalNumber('evidenceRetentionDays'),
            auditRetentionDays: v.optionalNumber('auditRetentionDays'),
            redactionTerms: v.text('redactionTerms').split('\n').map((x) => x.trim()).filter(Boolean),
          });
        }}
      >
        <h3 className="wide">{t('settings.retention')}</h3>
        <p className="hint wide">{t('settings.retentionHint')}</p>
        <Input name="assessmentRetentionMonths" type="number" min={12} max={240} label={t('settings.assessmentRetention')} defaultValue={s.assessmentRetentionMonths ?? ''} />
        <Input name="evidenceRetentionDays" type="number" min={0} max={3650} label={t('settings.evidenceRetention')} defaultValue={s.evidenceRetentionDays ?? ''} />
        <Input name="auditRetentionDays" type="number" min={90} max={3650} label={t('settings.auditRetention')} defaultValue={s.auditRetentionDays ?? ''} />
        <h3 className="wide">{t('settings.redaction')}</h3>
        <TextArea name="redactionTerms" label={t('settings.redactionTerms')} hint={t('settings.redactionHint')} defaultValue={(s.redactionTerms ?? []).join('\n')} rows={5} />
        <SaveButton busy={busy} />
      </Form>
    </Card>
  );
}

function Categories() {
  const { t } = useText();
  const org = useOrg();
  const query = useApi<CategoryView[]>(org.api('categories'));
  const [edit, setEdit] = useState<CategoryView | 'new' | null>(null);
  const [remove, setRemove] = useState<CategoryView | null>(null);
  return (
    <Card
      title={t('settings.categories')}
      actions={
        <button type="button" className="button small" onClick={() => { setEdit('new'); }}>
          <Icon name="plus" /> {t('settings.newCategory')}
        </button>
      }
    >
      <p className="hint">{t('settings.categoriesHint')}</p>
      <Loaded query={query}>
        {(rows) => (
          <ul className="rows">
            {rows.map((c) => (
              <li key={c.id}>
                <div>
                  {c.name}
                  <span className="small">{t('template.controls', { n: c.controls })}</span>
                </div>
                <span className="buttons">
                  <button type="button" className="button small" aria-label={`${t('common.edit')}: ${c.name}`} onClick={() => { setEdit(c); }}>
                    {t('common.edit')}
                  </button>
                  <button type="button" className="button small" aria-label={`${t('common.delete')}: ${c.name}`} disabled={c.controls > 0} onClick={() => { setRemove(c); }}>
                    {t('common.delete')}
                  </button>
                </span>
              </li>
            ))}
          </ul>
        )}
      </Loaded>
      {edit && (
        <FormDialog
          title={t(edit === 'new' ? 'settings.newCategory' : 'settings.editCategory')}
          submit={t('common.save')}
          done={t('common.saved')}
          onClose={() => { setEdit(null); }}
          onSave={(v) => call(edit === 'new' ? 'POST' : 'PUT', org.api(edit === 'new' ? 'categories' : `categories/${edit.id}`), { name: v.text('name') })}
        >
          <Input name="name" label={t('common.name')} defaultValue={edit === 'new' ? '' : edit.name} maxLength={120} required wide />
        </FormDialog>
      )}
      {remove && <ConfirmDialog title={t('settings.deleteCategory')} text={t('settings.deleteCategoryText', { name: remove.name })} submit={t('common.delete')} done={t('common.deleted')} onClose={() => { setRemove(null); }} onSave={() => call('DELETE', org.api(`categories/${remove.id}`))} />}
    </Card>
  );
}

/** The link is shown once. It is passed on by hand, because the application sends no email. */
export function LinkDialog({ token, onClose }: { token: string; onClose: () => void }) {
  const { t } = useText();
  return (
    <Dialog title={t('member.link')} onClose={onClose}>
      <div className="dialog-body">
        <p>{t('member.linkText')}</p>
        <CopyBox label="member.link" value={`${window.location.origin}/set-password#${token}`} />
        <footer className="buttons">
          <button type="button" className="button primary" onClick={onClose}>
            {t('common.close')}
          </button>
        </footer>
      </div>
    </Dialog>
  );
}

function Members() {
  const { t, tk, time, error: text } = useText();
  const org = useOrg();
  const me = useMe();
  const options = useOptions();
  const query = useApi<MemberView[]>(org.api('members'));
  const info = useApi<Info>('info');
  const { run, busy, error } = useChange();
  const [add, setAdd] = useState(false);
  const [role, setRole] = useState<MemberView | null>(null);
  const [remove, setRemove] = useState<MemberView | null>(null);
  const [link, setLink] = useState<string | null>(null);
  return (
    <Card
      title={t('settings.members')}
      actions={
        info.data?.localLogin && (
          <button type="button" className="button small" onClick={() => { setAdd(true); }}>
            <Icon name="plus" /> {t('member.add')}
          </button>
        )
      }
    >
      {info.data?.localLogin === false && <p className="about">{t('member.fromProvider')}</p>}
      {error && <Alert>{text(error)}</Alert>}
      <Loaded query={query}>
        {(rows) => (
          <List
            label={t('settings.members')}
            rows={rows}
            id={(m) => m.userId}
            columns={[
              {
                label: t('common.name'),
                render: (m) => (
                  <>
                    {m.name} {m.pending && <Badge kind="warning">{t('member.pending')}</Badge>} {m.disabled && <Badge kind="bad">{t('member.disabled')}</Badge>}
                    <span className="small">{m.email}</span>
                  </>
                ),
              },
              {
                label: t('member.role'),
                render: (m) => (
                  <>
                    {tk('role', m.role)}
                    {m.roleFromProvider && <span className="small">{t('member.singleSignOn')}</span>}
                  </>
                ),
              },
              { label: t('member.twoStep'), render: (m) => t(m.totpEnabled ? 'common.yes' : m.singleSignOn ? 'member.twoStepProvider' : 'common.no') },
              { label: t('member.lastSignIn'), render: (m) => time(m.lastSignInAt) },
              {
                label: t('common.actions'),
                render: (m) => (
                  <span className="buttons">
                    <button type="button" className="button small" aria-label={`${t('member.changeRole')}: ${m.name}`} onClick={() => { setRole(m); }}>
                      {t('member.changeRole')}
                    </button>
                    {m.userId !== me.id && !m.singleSignOn && info.data?.localLogin && (
                      <button
                        type="button"
                        className="button small"
                        disabled={busy}
                        aria-label={`${t('member.newLink')}: ${m.name}`}
                        onClick={() => void run(() => call<LinkToken>('POST', org.api(`members/${m.userId}/setup-link`))).then((done) => { setLink(done?.value.token ?? null); })}
                      >
                        {t('member.newLink')}
                      </button>
                    )}
                    <button type="button" className="button small" aria-label={`${t('common.remove')}: ${m.name}`} onClick={() => { setRemove(m); }}>
                      {t('common.remove')}
                    </button>
                  </span>
                ),
              },
            ]}
          />
        )}
      </Loaded>
      <h3>{t('member.roles')}</h3>
      <dl className="facts">
        {Roles.map((r) => (
          <div key={r}>
            <dt>{tk('role', r)}</dt>
            <dd>{tk('roleText', r)}</dd>
          </div>
        ))}
      </dl>
      {add && (
        <FormDialog
          title={t('member.add')}
          submit={t('common.add')}
          done={t('member.added')}
          onClose={() => { setAdd(false); }}
          onSave={(v) => call<LinkToken>('POST', org.api('members'), { name: v.text('name'), email: v.text('email'), role: v.text('role') })}
          onDone={(done) => { setLink((done as LinkToken).token); }}
        >
          <Input name="name" label={t('common.name')} maxLength={120} required wide />
          <Input name="email" type="email" label={t('common.email')} maxLength={254} required wide />
          <Select name="role" label={t('member.role')} options={options('role', Roles)} defaultValue="contributor" required wide />
        </FormDialog>
      )}
      {role && (
        <FormDialog title={t('member.changeRole')} submit={t('common.save')} done={t('common.saved')} onClose={() => { setRole(null); }} onSave={(v) => call('PUT', org.api(`members/${role.userId}`), { role: v.text('role') })}>
          <p className="wide">{role.name}</p>
          {role.roleFromProvider && <div className="wide"><Alert kind="info">{t('member.roleFromProvider')}</Alert></div>}
          <Select name="role" label={t('member.role')} options={options('role', Roles)} defaultValue={role.role} required wide />
        </FormDialog>
      )}
      {remove && <ConfirmDialog title={t('member.remove')} text={t('member.removeText', { name: remove.name })} submit={t('common.remove')} done={t('member.removed')} onClose={() => { setRemove(null); }} onSave={() => call('DELETE', org.api(`members/${remove.userId}`))} />}
      {link && <LinkDialog token={link} onClose={() => { setLink(null); }} />}
    </Card>
  );
}

function Tokens() {
  const { t, date, time } = useText();
  const org = useOrg();
  const query = useApi<TokenView[]>(org.api('import-tokens'));
  const [add, setAdd] = useState(false);
  const [remove, setRemove] = useState<TokenView | null>(null);
  const [created, setCreated] = useState<string | null>(null);
  const command = `curl -H "Authorization: Bearer $TOKEN" -F file=@report.json ${window.location.origin}/api/v1/ingest`;
  return (
    <Card
      title={t('settings.tokens')}
      actions={
        <button type="button" className="button small" onClick={() => { setAdd(true); }}>
          <Icon name="plus" /> {t('token.new')}
        </button>
      }
    >
      <p className="hint">{t('token.intro')}</p>
      <pre>{command}</pre>
      <Loaded query={query}>
        {(rows) =>
          rows.length === 0 ? (
            <Empty icon="import" title={t('token.none')} />
          ) : (
            <List
              label={t('settings.tokens')}
              rows={rows}
              id={(x) => x.id}
              columns={[
                { label: t('common.name'), render: (x) => x.name },
                { label: t('common.createdAt'), render: (x) => date(x.createdAt) },
                { label: t('token.expiresAt'), render: (x) => date(x.expiresAt) },
                { label: t('token.lastUsedAt'), render: (x) => time(x.lastUsedAt) },
                {
                  label: t('common.actions'),
                  render: (x) => (
                    <button type="button" className="button small" aria-label={`${t('common.delete')}: ${x.name}`} onClick={() => { setRemove(x); }}>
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
          title={t('token.new')}
          submit={t('common.create')}
          onClose={() => { setAdd(false); }}
          onSave={(v) => call<NewToken>('POST', org.api('import-tokens'), { name: v.text('name'), days: v.number('days') })}
          onDone={(done) => { setCreated((done as NewToken).token); }}
        >
          <Input name="name" label={t('common.name')} hint={t('token.nameHint')} maxLength={80} required wide />
          <Input name="days" type="number" label={t('token.days')} defaultValue={180} min={1} max={366} required />
        </FormDialog>
      )}
      {created && (
        <Dialog title={t('token.created')} onClose={() => { setCreated(null); }}>
          <div className="dialog-body">
            <p>{t('token.createdText')}</p>
            <CopyBox label="token.created" value={created} />
            <footer className="buttons">
              <button type="button" className="button primary" onClick={() => { setCreated(null); }}>
                {t('common.close')}
              </button>
            </footer>
          </div>
        </Dialog>
      )}
      {remove && <ConfirmDialog title={t('token.delete')} text={t('token.deleteText', { name: remove.name })} submit={t('common.delete')} done={t('common.deleted')} onClose={() => { setRemove(null); }} onSave={() => call('DELETE', org.api(`import-tokens/${remove.id}`))} />}
    </Card>
  );
}

export function AuditList({ page }: { page: PagedOfAuditRow }) {
  const { t, tk, time, named } = useText();
  return (
    <List
      label={t('settings.audit')}
      rows={page.items}
      id={(a) => String(a.id)}
      columns={[
        { label: t('audit.at'), render: (a) => <span className="nowrap">{time(a.at)}</span> },
        { label: t('audit.actor'), render: (a) => named(a.actor) },
        { label: t('audit.action'), render: (a) => tk('audit', a.action) },
        { label: t('audit.detail'), render: (a) => named(a.detail) },
      ]}
    />
  );
}

function Audit() {
  const { t } = useText();
  const org = useOrg();
  const filters = useFilters();
  const query = useApi<PagedOfAuditRow>(withQuery(org.api('audit'), { search: filters.get('search'), from: filters.get('from'), to: filters.get('to'), page: filters.get('page') }), true);
  return (
    <Card title={t('settings.audit')}>
      <p className="hint">{t('audit.intro')}</p>
      <div className="filters">
        <SearchBox filters={filters} label={t('audit.search')} />
        <label className="filter-date">
          {t('audit.from')} <input type="date" value={filters.get('from')} onChange={(e) => { filters.set({ from: e.target.value }); }} />
        </label>
        <label className="filter-date">
          {t('audit.to')} <input type="date" value={filters.get('to')} onChange={(e) => { filters.set({ to: e.target.value }); }} />
        </label>
      </div>
      <Loaded query={query}>
        {(page) =>
          page.items.length === 0 ? (
            <NothingFound filters={filters} />
          ) : (
            <>
              <AuditList page={page} />
              <Pager page={page} filters={filters} />
            </>
          )
        }
      </Loaded>
    </Card>
  );
}

export default function Settings() {
  const { t } = useText();
  const org = useOrg();
  const query = useApi<OrganizationView>(org.api());
  const manage = org.can('manage');
  const base = org.page('settings');
  if (!org.can('audit')) return <Alert>{t('error.forbidden')}</Alert>;
  const categories = { to: `${base}/categories`, label: t('settings.categories') };
  const audit = { to: `${base}/audit`, label: t('settings.audit') };
  const tabs = manage
    ? [
        { to: base, label: t('settings.general'), end: true },
        { to: `${base}/members`, label: t('settings.members') },
        { to: `${base}/classification`, label: t('settings.classification') },
        categories,
        { to: `${base}/privacy`, label: t('settings.privacy') },
        { to: `${base}/tokens`, label: t('settings.tokens') },
        { to: `${base}/webhook`, label: t('settings.webhook') },
        audit,
      ]
    : [categories, audit];
  return (
    <Page title={t('nav.settings')} intro={org.name}>
      <Tabs items={tabs} />
      <Loaded query={query}>
        {(data) =>
          manage ? (
            <Routes>
              <Route index element={<General data={data} />} />
              <Route path="members" element={<Members />} />
              <Route path="classification" element={<Classification data={data} />} />
              <Route path="categories" element={<Categories />} />
              <Route path="privacy" element={<Privacy data={data} />} />
              <Route path="tokens" element={<Tokens />} />
              <Route path="webhook/*" element={<Webhooks />} />
              <Route path="audit" element={<Audit />} />
              <Route path="*" element={<Navigate to={base} replace />} />
            </Routes>
          ) : (
            <Routes>
              <Route path="categories" element={<Categories />} />
              <Route path="audit" element={<Audit />} />
              <Route path="*" element={<Navigate to={`${base}/categories`} replace />} />
            </Routes>
          )
        }
      </Loaded>
    </Page>
  );
}
