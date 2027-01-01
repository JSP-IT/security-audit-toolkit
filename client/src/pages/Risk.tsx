import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { call, useApi, useChange } from '../api/client';
import type { ActionStatus, ActionView, Info, RiskView } from '../api/types';
import { useText, type Key } from '../i18n';
import { useMe, useOrg } from '../session';
import { Alert, Badge, Card, ConfirmDialog, Due, Form, FormDialog, Icon, Input, Loaded, Page, PersonName, SeverityBadge, TextArea, type Values } from '../ui';
import { ExportButton } from './ActionExport';
import { RiskStatusBadge } from './Risks';
import { EvidencePicker, PersonSelect, RiskFields, riskValues, UploadFields, uploadForm, useSteps } from './parts';

export function ActionStatusBadge({ value }: { value: ActionStatus }) {
  const { tk } = useText();
  const kind = { open: 'neutral', inProgress: 'info', done: 'good', verified: 'good' } as const;
  return <Badge kind={kind[value]}>{tk('actionStatus', value)}</Badge>;
}

const Decisions = {
  submit: { noteRequired: false },
  verify: { noteRequired: true },
  reject: { noteRequired: true },
  accept: { noteRequired: true },
  reopen: { noteRequired: true },
} as const;
type Decision = keyof typeof Decisions;

function DecisionDialog({ risk, decision, onClose }: { risk: RiskView; decision: Decision; onClose: () => void }) {
  const { t } = useText();
  const org = useOrg();
  return (
    <FormDialog
      title={t(`decision.${decision}`)}
      submit={t(`decision.${decision}`)}
      done={t(`decision.${decision}Done`)}
      onClose={onClose}
      onSave={(v) => call('POST', org.api(`risks/${risk.id}/decision`), { decision, note: v.optional('note'), until: v.optional('until'), rowVersion: risk.rowVersion })}
    >
      <p className="wide">{t(`decision.${decision}Text`)}</p>
      {Decisions[decision].noteRequired && <TextArea name="note" label={t(decision === 'verify' ? 'decision.howVerified' : 'decision.reason')} minLength={5} maxLength={4000} required />}
      {decision === 'accept' && <Input name="until" type="date" label={t('decision.until')} hint={t('decision.untilHint')} />}
    </FormDialog>
  );
}

function ActionFields({ action }: { action?: ActionView }) {
  const { t } = useText();
  return (
    <>
      <Input name="title" label={t('common.title')} defaultValue={action?.title} maxLength={200} required wide />
      <TextArea name="instructions" label={t('action.instructions')} defaultValue={action?.instructions} maxLength={8000} />
      <PersonSelect name="assigneeId" label={t('action.assignee')} value={action?.assignee?.id} />
      <Input name="dueOn" type="date" label={t('common.dueOn')} defaultValue={action?.dueOn ?? ''} />
    </>
  );
}

const actionValues = (v: Values, rowVersion: number) => ({ title: v.text('title'), instructions: v.optional('instructions'), assigneeId: v.optional('assigneeId'), dueOn: v.optional('dueOn'), rowVersion });

/** The next step of an action: start, finish, or take back. */
export function ActionButtons({ action, mayWork }: { action: ActionView; mayWork: boolean }) {
  const { t, error: text } = useText();
  const org = useOrg();
  const { run, busy, error } = useChange();
  if (!mayWork || action.status === 'verified') return null;
  const button = (status: ActionStatus, key: Key, primary = false) => (
    <button
      type="button"
      className={primary ? 'button small primary' : 'button small'}
      disabled={busy}
      aria-label={`${t(key)}: ${action.title}`}
      onClick={() => void run(() => call('POST', org.api(`actions/${action.id}/status`), { status, rowVersion: action.rowVersion }))}
    >
      {t(key)}
    </button>
  );
  return (
    <span className="buttons">
      {error && <Alert>{text(error)}</Alert>}
      {action.status === 'open' && button('inProgress', 'action.start')}
      {action.status !== 'done' && button('done', 'action.finish', true)}
      {action.status === 'done' && button('inProgress', 'action.takeBack')}
    </span>
  );
}

function Actions({ risk, open }: { risk: RiskView; open: boolean }) {
  const { t } = useText();
  const org = useOrg();
  const me = useMe();
  const [edit, setEdit] = useState<ActionView | 'new' | null>(null);
  const [remove, setRemove] = useState<ActionView | null>(null);
  const mayEdit = risk.canEdit && open;
  const buttons = mayEdit && (
    <>
      {risk.actions.some((a) => a.status === 'open' || a.status === 'inProgress') && <ExportButton query={{ riskId: risk.id }} small />}
      <button type="button" className="button small" onClick={() => { setEdit('new'); }}>
        <Icon name="plus" /> {t('action.new')}
      </button>
    </>
  );
  return (
    <Card title={t('risk.actions')} actions={buttons}>
      {risk.actions.length === 0 ? (
        <p className="nothing">{t('risk.noActions')}</p>
      ) : (
        <ul className="rows">
          {risk.actions.map((a) => (
            <li key={a.id} className="action-row">
              <div>
                <strong>{a.title}</strong>
                <span className="small">
                  <ActionStatusBadge value={a.status} /> <PersonName person={a.assignee} /> · <Due date={a.dueOn} overdue={a.overdue} />
                </span>
                {a.instructions && <p className="prewrap">{a.instructions}</p>}
              </div>
              <span className="buttons">
                <ActionButtons action={a} mayWork={open && (risk.canEdit || (org.can('contribute') && a.assignee?.id === me.id))} />
                {mayEdit && a.status !== 'verified' && (
                  <>
                    <button type="button" className="button small" aria-label={`${t('common.edit')}: ${a.title}`} onClick={() => { setEdit(a); }}>
                      {t('common.edit')}
                    </button>
                    <button type="button" className="button small" aria-label={`${t('common.delete')}: ${a.title}`} onClick={() => { setRemove(a); }}>
                      {t('common.delete')}
                    </button>
                  </>
                )}
              </span>
            </li>
          ))}
        </ul>
      )}
      {edit && (
        <FormDialog
          title={t(edit === 'new' ? 'action.new' : 'action.edit')}
          submit={t('common.save')}
          done={t('common.saved')}
          onClose={() => { setEdit(null); }}
          onSave={(v) => (edit === 'new' ? call('POST', org.api(`risks/${risk.id}/actions`), actionValues(v, 0)) : call('PUT', org.api(`actions/${edit.id}`), actionValues(v, edit.rowVersion)))}
        >
          <ActionFields action={edit === 'new' ? undefined : edit} />
        </FormDialog>
      )}
      {remove && (
        <ConfirmDialog title={t('action.delete')} text={t('action.deleteText', { title: remove.title })} submit={t('common.delete')} done={t('common.deleted')} onClose={() => { setRemove(null); }} onSave={() => call('DELETE', org.api(`actions/${remove.id}`))} />
      )}
    </Card>
  );
}

function Comments({ risk }: { risk: RiskView }) {
  const { t, time } = useText();
  const org = useOrg();
  const { run, busy, error } = useChange();
  const [remove, setRemove] = useState<string | null>(null);
  const path = org.api(`risks/${risk.id}/comments`);
  return (
    <Card title={t('risk.comments')}>
      {risk.comments.length === 0 && <p className="nothing">{t('risk.noComments')}</p>}
      <ul className="comments">
        {risk.comments.map((c) => (
          <li key={c.id}>
            <span className="small">
              <strong>{c.author ?? '–'}</strong> · {time(c.at)}
              {(c.own || org.can('manage')) && (
                <button type="button" className="link" onClick={() => { setRemove(c.id); }}>
                  {t('common.delete')}
                </button>
              )}
            </span>
            <p className="prewrap">{c.body}</p>
          </li>
        ))}
      </ul>
      {org.can('contribute') && (
        <Form
          key={risk.comments.length}
          error={error}
          onSubmit={(v) => void run(() => call('POST', path, { body: v.text('body') }))}
        >
          <TextArea name="body" label={t('risk.newComment')} maxLength={4000} required />
          <button type="submit" className="button" disabled={busy}>
            {t('risk.sendComment')}
          </button>
        </Form>
      )}
      {remove && <ConfirmDialog title={t('risk.deleteComment')} text={t('risk.deleteCommentText')} submit={t('common.delete')} done={t('common.deleted')} onClose={() => { setRemove(null); }} onSave={() => call('DELETE', `${path}/${remove}`)} />}
    </Card>
  );
}

function Content({ risk }: { risk: RiskView }) {
  const { t, tk, named, date, time, error: text } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const steps = useSteps();
  const info = useApi<Info>('info');
  const { run, busy, error } = useChange();
  const [dialog, setDialog] = useState<'edit' | 'delete' | 'link' | 'upload' | Decision | null>(null);
  const path = org.api(`risks/${risk.id}`);
  const open = risk.status === 'open' || risk.status === 'inTreatment';
  const close = () => {
    setDialog(null);
  };
  const decide = (decision: Decision, primary = false) => (
    <button type="button" className={primary ? 'button primary' : 'button'} onClick={() => { setDialog(decision); }}>
      {t(`decision.${decision}`)}
    </button>
  );
  return (
    <Page
      title={`R-${risk.number} ${risk.title}`}
      back={{ to: org.page('risks'), label: t('nav.risks') }}
      intro={
        <>
          <SeverityBadge value={risk.severity} /> <RiskStatusBadge value={risk.status} />
        </>
      }
      actions={
        <>
          {open && risk.canEdit && decide('submit', true)}
          {risk.status === 'pendingVerification' && org.can('audit') && (
            <>
              {decide('verify', true)}
              {decide('reject')}
            </>
          )}
          {open && org.can('audit') && decide('accept')}
          {(risk.status === 'closed' || risk.status === 'accepted') && org.can('audit') && decide('reopen')}
          {open && risk.canEdit && (
            <button type="button" className="button" onClick={() => { setDialog('edit'); }}>
              {t('common.edit')}
            </button>
          )}
          {org.can('manage') && (
            <button type="button" className="button danger-outline" onClick={() => { setDialog('delete'); }}>
              {t('common.delete')}
            </button>
          )}
        </>
      }
    >
      {error && <Alert>{text(error)}</Alert>}
      {risk.status === 'pendingVerification' && <Alert kind="info">{t('risk.waiting')}</Alert>}
      {risk.status === 'accepted' && (
        <Alert kind="info">
          <strong>{t('risk.acceptedBy', { name: risk.decidedBy ?? '–', time: time(risk.decidedAt) })}</strong> {risk.acceptanceReason} {risk.acceptedUntil && t('risk.acceptedUntil', { date: date(risk.acceptedUntil) })}
        </Alert>
      )}
      {risk.status === 'closed' && (
        <Alert kind="success">
          <strong>{t('risk.closedBy', { name: risk.decidedBy ?? '–', time: time(risk.closedAt) })}</strong> {risk.closingNote}
        </Alert>
      )}
      <div className="grid two-one">
        <div className="stack">
          <Card title={t('common.description')}>
            <p className="prewrap">{risk.description || '–'}</p>
            <h3>{t('risk.remediation')}</h3>
            <p className="prewrap">{risk.remediation || '–'}</p>
          </Card>
          <Actions risk={risk} open={open} />
          <Comments risk={risk} />
        </div>
        <div className="stack">
          <Card title={t('common.details')}>
            <dl>
              <dt>{t('risk.likelihood')}</dt>
              <dd>
                {risk.likelihood} – {steps.likelihood[risk.likelihood - 1]}
              </dd>
              <dt>{t('risk.impact')}</dt>
              <dd>
                {risk.impact} – {steps.impact[risk.impact - 1]}
              </dd>
              <dt>{t('risk.score')}</dt>
              <dd>{risk.score} / 25</dd>
              <dt>{t('common.category')}</dt>
              <dd>{risk.category ?? '–'}</dd>
              <dt>{t('common.owner')}</dt>
              <dd>
                <PersonName person={risk.owner} />
              </dd>
              <dt>{t('common.dueOn')}</dt>
              <dd>
                <Due date={risk.dueOn} overdue={risk.overdue} />
              </dd>
              {risk.source && (
                <>
                  <dt>{t('risk.source')}</dt>
                  <dd>
                    <Link to={org.page(`assessments/${risk.source.assessmentId}?search=${encodeURIComponent(risk.source.code)}`)}>
                      {risk.source.code} {risk.source.title}
                    </Link>
                    <span className="small">{risk.source.assessmentTitle}</span>
                  </dd>
                </>
              )}
              <dt>{t('common.createdAt')}</dt>
              <dd>{date(risk.createdAt)}</dd>
            </dl>
          </Card>
          <Card
            title={t('risk.attachments')}
            actions={
              org.can('contribute') && (
                <>
                  <button type="button" className="button small" onClick={() => { setDialog('upload'); }}>
                    {t('common.upload')}
                  </button>
                  <button type="button" className="button small" onClick={() => { setDialog('link'); }}>
                    {t('evidence.linkButton')}
                  </button>
                </>
              )
            }
          >
            {risk.attachments.length === 0 && <p className="nothing">{t('risk.noAttachments')}</p>}
            <ul className="rows">
              {risk.attachments.map((a) => (
                <li key={a.evidenceId}>
                  <Link to={org.page(`evidence/${a.evidenceId}`)}>{a.title}</Link>
                  {org.can('contribute') && (
                    <button type="button" className="button small" disabled={busy} aria-label={t('evidence.unlinkThis', { title: a.title })} onClick={() => void run(() => call('DELETE', `${path}/attachments/${a.evidenceId}`))}>
                      {t('evidence.unlink')}
                    </button>
                  )}
                </li>
              ))}
            </ul>
          </Card>
          <Card title={t('risk.history')}>
            <ul className="history">
              {risk.history.map((h) => (
                <li key={h.id}>
                  <span className="small">
                    {time(h.at)} · {named(h.actor)}
                  </span>
                  {tk('audit', h.action)}
                </li>
              ))}
            </ul>
          </Card>
        </div>
      </div>
      {dialog === 'edit' && (
        <FormDialog wide title={t('risk.edit')} submit={t('common.save')} done={t('common.saved')} onClose={close} onSave={(v) => call('PUT', path, { ...riskValues(v), rowVersion: risk.rowVersion })}>
          <RiskFields start={{ ...risk, ownerId: risk.owner?.id }} />
        </FormDialog>
      )}
      {dialog === 'delete' && (
        <ConfirmDialog title={t('risk.delete')} text={t('risk.deleteText', { title: `R-${risk.number} ${risk.title}` })} submit={t('common.delete')} done={t('common.deleted')} onClose={close} onSave={() => call('DELETE', path)} onDone={() => void navigate(org.page('risks'))} />
      )}
      {dialog === 'link' && <EvidencePicker not={risk.attachments.map((a) => a.evidenceId)} onClose={close} onPick={(id) => call('POST', `${path}/attachments`, { evidenceId: id })} />}
      {dialog === 'upload' && info.data && (
        <FormDialog title={t('evidence.add')} submit={t('common.upload')} done={t('evidence.added')} onClose={close} onSave={(v) => call('POST', org.api('evidence'), uploadForm(v, { riskId: risk.id }))}>
          <UploadFields maxBytes={info.data.maxUploadBytes} />
        </FormDialog>
      )}
      {dialog && dialog in Decisions && <DecisionDialog risk={risk} decision={dialog as Decision} onClose={close} />}
    </Page>
  );
}

export default function Risk() {
  const { id } = useParams();
  const org = useOrg();
  const query = useApi<RiskView>(org.api(`risks/${id ?? ''}`));
  return <Loaded query={query}>{(risk) => <Content risk={risk} />}</Loaded>;
}
