import { useState } from 'react';
import { Link, Navigate, Route, Routes, useNavigate, useParams } from 'react-router';
import { call, useApi, useChange, withQuery } from '../api/client';
import type { DeliveryRow, DeliveryStatus, NewSecret, NewWebhook, PagedOfDeliveryRow, WebhookRow } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Badge, Card, Checkbox, ConfirmDialog, CopyBox, Dialog, Empty, FilterSelect, Form, FormDialog, Icon, Input, List, Loaded, NothingFound, Pager, useFilters, useOptions, useToast, type Values } from '../ui';

/** The server has the same limit. */
const Most = 5;

const Kinds: Record<DeliveryStatus, 'neutral' | 'good' | 'bad'> = { pending: 'neutral', delivered: 'good', failed: 'bad' };

/** Why an attempt failed, with the number of the answer when there was one. */
function Reason({ delivery }: { delivery: DeliveryRow }) {
  const { tk } = useText();
  if (!delivery.error) return null;
  return (
    <>
      {tk('webhookError', delivery.error)}
      {delivery.httpStatus !== null && ` (HTTP ${String(delivery.httpStatus)})`}
    </>
  );
}

function SecretField({ hint }: { hint: string }) {
  const { t } = useText();
  // Not a password field: a browser would offer to remember it, and the secret is pasted from the receiver.
  return <Input name="secret" label={t('webhook.secret')} hint={hint} maxLength={500} autoComplete="off" spellCheck={false} wide />;
}

/** The secret that the server made. It is told only once, so this stays over the change of the page. */
function MadeSecret({ value, onClose }: { value: string; onClose: () => void }) {
  const { t } = useText();
  return (
    <Dialog title={t('webhook.secretMade')} onClose={onClose}>
      <div className="dialog-body">
        <p>{t('webhook.secretMadeText')}</p>
        <CopyBox label="webhook.secret" value={value} />
        <footer className="buttons">
          <button type="button" className="button primary" onClick={onClose}>
            {t('common.close')}
          </button>
        </footer>
      </div>
    </Dialog>
  );
}

function Fields({ data }: { data?: WebhookRow }) {
  const { t } = useText();
  return (
    <>
      <Input name="name" label={t('webhook.name')} hint={t('webhook.nameHint')} defaultValue={data?.name} maxLength={80} required wide />
      <Input name="url" type="url" label={t('webhook.url')} hint={t('webhook.urlHint')} defaultValue={data?.url} maxLength={500} required wide />
      {!data && <SecretField hint={t('webhook.secretHint')} />}
      <Checkbox name="enabled" label={t('webhook.enabled')} defaultChecked={data?.enabled} />
      <fieldset className="wide">
        <legend>{t('webhook.events')}</legend>
        <Checkbox name="assessmentCompleted" label={t('webhookEvent.assessment.completed')} defaultChecked={data?.assessmentCompleted} />
        <Checkbox name="includeReport" label={t('webhook.includeReport')} hint={t('webhook.includeReportHint')} defaultChecked={data?.includeReport} />
        <Checkbox name="riskCritical" label={t('webhookEvent.risk.critical')} defaultChecked={data?.riskCritical} />
      </fieldset>
    </>
  );
}

const values = (v: Values) => ({
  name: v.text('name'),
  url: v.text('url'),
  enabled: v.checked('enabled'),
  assessmentCompleted: v.checked('assessmentCompleted'),
  riskCritical: v.checked('riskCritical'),
  includeReport: v.checked('includeReport'),
  secret: v.optional('secret'),
});

function NewOne({ first, onSecret }: { first: boolean; onSecret: (secret: string | null) => void }) {
  const { t } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const toast = useToast();
  const { run, busy, error } = useChange();
  return (
    <Card title={t('webhook.add')} className="spaced">
      <p className="hint">{t('webhook.intro')}</p>
      <Form
        error={error}
        onSubmit={(v) => {
          void run(() => call<NewWebhook>('POST', org.api('webhooks'), values(v))).then((done) => {
            if (!done) return;
            toast(t('common.saved'));
            onSecret(done.value.secret);
            void navigate(org.page(`settings/webhook/${done.value.id}`), { replace: true });
          });
        }}
      >
        <Fields />
        <div className="buttons wide">
          <button type="submit" className="button primary" disabled={busy}>
            {t('common.save')}
          </button>
          {!first && (
            <Link className="button" to={org.page('settings/webhook')}>
              {t('common.cancel')}
            </Link>
          )}
        </div>
      </Form>
    </Card>
  );
}

function Settings({ data, onSecret }: { data: WebhookRow; onSecret: (secret: string | null) => void }) {
  const { t, time, error: text } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const toast = useToast();
  const { run, busy, error } = useChange();
  const test = useChange();
  const [tested, setTested] = useState<DeliveryRow | null>(null);
  const [change, setChange] = useState(false);
  const [remove, setRemove] = useState(false);
  const path = org.api(`webhooks/${data.id}`);
  return (
    <Card title={data.name} className="spaced">
      <Form
        error={error}
        onSubmit={(v) => {
          void run(() => call('PUT', path, values(v))).then((done) => {
            if (done) toast(t('common.saved'));
          });
        }}
      >
        <Fields data={data} />
        <div className="buttons wide">
          <button type="submit" className="button primary" disabled={busy}>
            {t('common.save')}
          </button>
          <button
            type="button"
            className="button"
            disabled={test.busy}
            onClick={() => {
              setTested(null);
              void test.run(() => call<DeliveryRow>('POST', `${path}/test`)).then((done) => { setTested(done?.value ?? null); });
            }}
          >
            {t('webhook.test')}
          </button>
          <button type="button" className="button" onClick={() => { setChange(true); }}>
            {t('webhook.changeSecret')}
          </button>
          <button type="button" className="button" onClick={() => { setRemove(true); }}>
            {t('common.delete')}
          </button>
        </div>
      </Form>
      {test.error && <Alert>{text(test.error)}</Alert>}
      {tested && (tested.error ? <Alert><Reason delivery={tested} /></Alert> : <Alert kind="success">{t('webhook.testDone')}</Alert>)}
      <p className="hint">{t('webhook.secretFrom', { time: time(data.secretCreatedAt) })}</p>
      {change && (
        <FormDialog
          title={t('webhook.changeSecret')}
          submit={t('common.save')}
          done={t('common.saved')}
          onClose={() => { setChange(false); }}
          onSave={(v) => call<NewSecret>('POST', `${path}/secret`, { secret: v.optional('secret') })}
          onDone={(done) => { onSecret((done as NewSecret).secret); }}
        >
          <SecretField hint={t('webhook.secretHint')} />
        </FormDialog>
      )}
      {remove && (
        <ConfirmDialog
          title={t('webhook.delete')}
          text={t('webhook.deleteText')}
          submit={t('common.delete')}
          done={t('common.deleted')}
          onClose={() => { setRemove(false); }}
          onSave={() => call('DELETE', path)}
          onDone={() => void navigate(org.page('settings/webhook'))}
        />
      )}
    </Card>
  );
}

function History({ webhook }: { webhook: WebhookRow }) {
  const { t, tk, time, error: text } = useText();
  const org = useOrg();
  const filters = useFilters();
  const options = useOptions();
  const path = org.api(`webhooks/${webhook.id}/deliveries`);
  const query = useApi<PagedOfDeliveryRow>(withQuery(path, { status: filters.get('status'), page: filters.get('page') }), true);
  const { run, busy, error } = useChange();
  return (
    <Card
      title={t('webhook.history')}
      className="spaced"
      actions={
        <button type="button" className="button small" onClick={() => void query.refetch()}>
          {t('webhook.refresh')}
        </button>
      }
    >
      <p className="hint">{t('webhook.historyHint')}</p>
      {webhook.failedLately > 0 && <Alert>{t('webhook.failedText', { n: webhook.failedLately })}</Alert>}
      <div className="filters">
        <FilterSelect filters={filters} name="status" label={t('filter.anyStatus')} options={options('deliveryStatus', ['pending', 'delivered', 'failed'])} />
      </div>
      {error && <Alert>{text(error)}</Alert>}
      <Loaded query={query}>
        {(page) =>
          page.items.length === 0 ? (
            filters.any ? <NothingFound filters={filters} /> : <Empty icon="import" title={t('webhook.none')} />
          ) : (
            <>
              <List
                label={t('webhook.history')}
                rows={page.items}
                id={(d) => d.id}
                columns={[
                  { label: t('common.createdAt'), render: (d) => <span className="nowrap">{time(d.createdAt)}</span> },
                  {
                    label: t('webhook.event'),
                    render: (d) => (
                      <>
                        {tk('webhookEvent', d.event)}
                        <span className="small">
                          {d.subject} {d.reportLeftOut && t('webhook.reportLeftOut')}
                        </span>
                      </>
                    ),
                  },
                  {
                    label: t('webhook.status'),
                    render: (d) => (
                      <>
                        <Badge kind={Kinds[d.status]}>{tk('deliveryStatus', d.status)}</Badge>
                        <span className="small">
                          <Reason delivery={d} />
                        </span>
                      </>
                    ),
                  },
                  { label: t('webhook.attempts'), render: (d) => d.attempts },
                  { label: t('webhook.nextAttempt'), render: (d) => <span className="nowrap">{time(d.nextAttemptAt)}</span> },
                  {
                    label: t('common.actions'),
                    render: (d) =>
                      d.status === 'failed' &&
                      d.event !== 'webhook.test' && (
                        <button
                          type="button"
                          className="button small"
                          disabled={busy || !webhook.enabled}
                          aria-label={`${t('webhook.retry')}: ${d.subject}`}
                          onClick={() => void run(() => call('POST', `${path}/${d.id}/retry`))}
                        >
                          {t('webhook.retry')}
                        </button>
                      ),
                  },
                ]}
              />
              <Pager page={page} filters={filters} />
            </>
          )
        }
      </Loaded>
    </Card>
  );
}

function One({ webhooks, onSecret }: { webhooks: WebhookRow[]; onSecret: (secret: string | null) => void }) {
  const { t } = useText();
  const org = useOrg();
  const { id } = useParams();
  const webhook = webhooks.find((w) => w.id === id);
  if (!webhook) return <Navigate to={org.page('settings/webhook')} replace />;
  return (
    <>
      <Link className="back" to={org.page('settings/webhook')}>
        ← {t('settings.webhook')}
      </Link>
      <Settings key={webhook.id} data={webhook} onSecret={onSecret} />
      <History webhook={webhook} />
    </>
  );
}

function All({ webhooks }: { webhooks: WebhookRow[] }) {
  const { t } = useText();
  const org = useOrg();
  const page = (path: string) => org.page(`settings/webhook/${path}`);
  if (webhooks.length === 0) return <Navigate to={page('new')} replace />;
  return (
    <Card
      title={t('settings.webhook')}
      className="spaced"
      actions={
        webhooks.length < Most && (
          <Link className="button small" to={page('new')}>
            <Icon name="plus" /> {t('webhook.add')}
          </Link>
        )
      }
    >
      <p className="hint">{t('webhook.intro')}</p>
      <List
        label={t('settings.webhook')}
        rows={webhooks}
        id={(w) => w.id}
        columns={[
          {
            label: t('webhook.name'),
            render: (w) => (
              <>
                <Link to={page(w.id)}>{w.name}</Link>
                <span className="small">{new URL(w.url).host}</span>
              </>
            ),
          },
          {
            label: t('webhook.events'),
            render: (w) => [w.assessmentCompleted && t('webhookEvent.assessment.completed'), w.riskCritical && t('webhookEvent.risk.critical')].filter(Boolean).join(', ') || '–',
          },
          { label: t('webhook.enabled'), render: (w) => <Badge kind={w.enabled ? 'good' : 'neutral'}>{t(w.enabled ? 'webhookState.on' : 'webhookState.off')}</Badge> },
          {
            label: t('webhook.failedLately'),
            align: 'right',
            render: (w) => (w.failedLately > 0 ? <Link to={page(`${w.id}?status=failed`)}><Badge kind="bad">{w.failedLately}</Badge></Link> : 0),
          },
        ]}
      />
      {webhooks.length >= Most && <p className="hint">{t('error.webhook_limit')}</p>}
    </Card>
  );
}

export function Webhooks() {
  const org = useOrg();
  const query = useApi<WebhookRow[]>(org.api('webhooks'));
  const [secret, setSecret] = useState<string | null>(null);
  return (
    <>
      <Loaded query={query}>
        {(webhooks) => (
          <Routes>
            <Route index element={<All webhooks={webhooks} />} />
            <Route path="new" element={<NewOne first={webhooks.length === 0} onSecret={setSecret} />} />
            <Route path=":id" element={<One webhooks={webhooks} onSecret={setSecret} />} />
            <Route path="*" element={<Navigate to={org.page('settings/webhook')} replace />} />
          </Routes>
        )}
      </Loaded>
      {secret && <MadeSecret value={secret} onClose={() => { setSecret(null); }} />}
    </>
  );
}
