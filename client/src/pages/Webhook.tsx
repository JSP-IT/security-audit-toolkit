import { useState } from 'react';
import { call, useApi, useChange, withQuery } from '../api/client';
import type { DeliveryRow, DeliveryStatus, NewSecret, PagedOfDeliveryRow, WebhookView } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Badge, Card, Checkbox, ConfirmDialog, CopyBox, Dialog, Empty, Form, FormDialog, Input, List, Loaded, Pager, useFilters, useToast } from '../ui';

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

function Settings({ data }: { data: WebhookView }) {
  const { t, time, error: text } = useText();
  const org = useOrg();
  const toast = useToast();
  const { run, busy, error } = useChange();
  const test = useChange();
  const [tested, setTested] = useState<DeliveryRow | null>(null);
  const [change, setChange] = useState(false);
  const [remove, setRemove] = useState(false);
  const [secret, setSecret] = useState<string | null>(null);
  const isNew = data.secretCreatedAt === null;
  return (
    <Card title={t('settings.webhook')} className="spaced">
      <p className="hint">{t('webhook.intro')}</p>
      <Form
        key={String(isNew)}
        error={error}
        onSubmit={(v) => {
          void run(() =>
            call<NewSecret>('PUT', org.api('webhook'), {
              url: v.text('url'),
              enabled: v.checked('enabled'),
              assessmentCompleted: v.checked('assessmentCompleted'),
              riskCritical: v.checked('riskCritical'),
              includeReport: v.checked('includeReport'),
              secret: v.optional('secret'),
            }),
          ).then((done) => {
            if (!done) return;
            toast(t('common.saved'));
            setSecret(done.value.secret);
          });
        }}
      >
        <Input name="url" type="url" label={t('webhook.url')} hint={t('webhook.urlHint')} defaultValue={data.url} maxLength={500} required wide />
        {isNew && <SecretField hint={t('webhook.secretHint')} />}
        <Checkbox name="enabled" label={t('webhook.enabled')} defaultChecked={data.enabled} />
        <fieldset className="wide">
          <legend>{t('webhook.events')}</legend>
          <Checkbox name="assessmentCompleted" label={t('webhookEvent.assessment.completed')} defaultChecked={data.assessmentCompleted} />
          <Checkbox name="includeReport" label={t('webhook.includeReport')} hint={t('webhook.includeReportHint')} defaultChecked={data.includeReport} />
          <Checkbox name="riskCritical" label={t('webhookEvent.risk.critical')} defaultChecked={data.riskCritical} />
        </fieldset>
        <div className="buttons wide">
          <button type="submit" className="button primary" disabled={busy}>
            {t('common.save')}
          </button>
          {!isNew && (
            <>
              <button
                type="button"
                className="button"
                disabled={test.busy}
                onClick={() => {
                  setTested(null);
                  void test.run(() => call<DeliveryRow>('POST', org.api('webhook/test'))).then((done) => { setTested(done?.value ?? null); });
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
            </>
          )}
        </div>
      </Form>
      {test.error && <Alert>{text(test.error)}</Alert>}
      {tested && (tested.error ? <Alert><Reason delivery={tested} /></Alert> : <Alert kind="success">{t('webhook.testDone')}</Alert>)}
      {!isNew && <p className="hint">{t('webhook.secretFrom', { time: time(data.secretCreatedAt) })}</p>}
      {change && (
        <FormDialog
          title={t('webhook.changeSecret')}
          submit={t('common.save')}
          done={t('common.saved')}
          onClose={() => { setChange(false); }}
          onSave={(v) => call<NewSecret>('POST', org.api('webhook/secret'), { secret: v.optional('secret') })}
          onDone={(done) => { setSecret((done as NewSecret).secret); }}
        >
          <SecretField hint={t('webhook.secretHint')} />
        </FormDialog>
      )}
      {secret && (
        <Dialog title={t('webhook.secretMade')} onClose={() => { setSecret(null); }}>
          <div className="dialog-body">
            <p>{t('webhook.secretMadeText')}</p>
            <CopyBox label="webhook.secret" value={secret} />
            <footer className="buttons">
              <button type="button" className="button primary" onClick={() => { setSecret(null); }}>
                {t('common.close')}
              </button>
            </footer>
          </div>
        </Dialog>
      )}
      {remove && (
        <ConfirmDialog title={t('webhook.delete')} text={t('webhook.deleteText')} submit={t('common.delete')} done={t('common.deleted')} onClose={() => { setRemove(false); }} onSave={() => call('DELETE', org.api('webhook'))} />
      )}
    </Card>
  );
}

function History({ enabled }: { enabled: boolean }) {
  const { t, tk, time, error: text } = useText();
  const org = useOrg();
  const filters = useFilters();
  const query = useApi<PagedOfDeliveryRow>(withQuery(org.api('webhook/deliveries'), { page: filters.get('page') }), true);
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
      {error && <Alert>{text(error)}</Alert>}
      <Loaded query={query}>
        {(page) =>
          page.items.length === 0 ? (
            <Empty icon="import" title={t('webhook.none')} />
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
                          disabled={busy || !enabled}
                          aria-label={`${t('webhook.retry')}: ${d.subject}`}
                          onClick={() => void run(() => call('POST', org.api(`webhook/deliveries/${d.id}/retry`)))}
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

export function Webhook() {
  const org = useOrg();
  const query = useApi<WebhookView>(org.api('webhook'));
  return (
    <Loaded query={query}>
      {(data) => (
        <>
          <Settings data={data} />
          {data.secretCreatedAt && <History enabled={data.enabled} />}
        </>
      )}
    </Loaded>
  );
}
