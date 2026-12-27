import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { call, useApi, useChange } from '../api/client';
import type { AssessmentView, CategoryView, ControlResult, Info, ItemChangeView, ItemView } from '../api/types';
import { Meter } from '../charts';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Badge, Card, ConfirmDialog, Due, FilterSelect, Form, FormDialog, Icon, Input, Loaded, Page, SearchBox, TextArea, useFilters, useOptions, useToast } from '../ui';
import { AssessmentStatusBadge } from './Assessments';
import { EvidencePicker, NewRiskDialog, PersonSelect, UploadFields, uploadForm } from './parts';

export const Results = ['met', 'partial', 'notMet', 'notApplicable', 'notAssessed'] as const;

export function ResultBadge({ value }: { value: ControlResult }) {
  const { tk } = useText();
  const icon = { met: 'check', partial: 'medium', notMet: 'close', notApplicable: 'circle', notAssessed: 'circle' } as const;
  return (
    <span className={`badge result ${value}`}>
      <Icon name={icon[value]} size={14} /> {tk('result', value)}
    </span>
  );
}

function History({ assessment, item }: { assessment: string; item: string }) {
  const { t, time } = useText();
  const org = useOrg();
  const query = useApi<ItemChangeView[]>(org.api(`assessments/${assessment}/items/${item}/history`));
  return (
    <Loaded query={query}>
      {(changes) =>
        changes.length === 0 ? (
          <p className="nothing">{t('assessment.noHistory')}</p>
        ) : (
          <ul className="history">
            {changes.map((c) => (
              <li key={`${c.at}-${c.to}-${c.notes}`}>
                <span className="small">
                  {time(c.at)} · {c.by}
                </span>
                <ResultBadge value={c.from} /> → <ResultBadge value={c.to} />
                {c.notes && <p>{c.notes}</p>}
              </li>
            ))}
          </ul>
        )
      }
    </Loaded>
  );
}

function Control({ item, assessment, locked }: { item: ItemView; assessment: AssessmentView; locked: boolean }) {
  const { t, tk, date, time, error: text } = useText();
  const org = useOrg();
  const info = useApi<Info>('info');
  const categories = useApi<CategoryView[]>(org.api('categories'));
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [dialog, setDialog] = useState<'link' | 'upload' | 'risk' | null>(null);
  const [history, setHistory] = useState(false);
  const { run, busy, error } = useChange();
  const path = org.api(`assessments/${assessment.id}/items/${item.id}`);
  const missing = item.evidenceRequired && item.evidence.filter((e) => !e.expired).length === 0 && item.result !== 'notApplicable';
  const editable = !locked && org.can('contribute');
  return (
    <li className="control">
      <button type="button" className="control-head" aria-expanded={open} onClick={() => { setOpen(!open); }}>
        <span className="chevron">
          <Icon name="chevron" size={16} />
        </span>
        <span className="code">{item.code}</span>
        <span className="grow">{item.title}</span>
        {missing && <Badge kind="warning">{t('assessment.evidenceMissing')}</Badge>}
        {item.evidence.length > 0 && (
          <span className="small">
            <Icon name="evidence" size={14} /> {item.evidence.length}
            <span className="sr-only"> {t('nav.evidence')}</span>
          </span>
        )}
        <ResultBadge value={item.result} />
      </button>
      {open && (
        <div className="control-body">
          {item.guidance && <p>{item.guidance}</p>}
          <p className="small">
            {t('template.weight')}: {item.weight}{' '}
            {item.frameworks.map((f) => (
              <span key={f.framework + f.reference} className="tag">
                {f.framework} {f.reference}
              </span>
            ))}
          </p>
          {editable ? (
            <Form
              // A saved change gives a new version, and the form starts again from it.
              key={item.rowVersion}
              error={error}
              onSubmit={(v) => {
                void run(() => call('PUT', path, { result: v.text('result'), notes: v.optional('notes'), rowVersion: item.rowVersion })).then((done) => {
                  if (done) toast(t('common.saved'));
                });
              }}
            >
              <fieldset className="segments wide">
                <legend>{t('assessment.result')}</legend>
                {Results.map((r) => (
                  <label key={r} className={`segment ${r}`}>
                    <input type="radio" name="result" value={r} defaultChecked={item.result === r} />
                    <span>{tk('result', r)}</span>
                  </label>
                ))}
              </fieldset>
              <TextArea name="notes" label={t('assessment.notes')} defaultValue={item.notes} maxLength={8000} />
              <div className="buttons wide">
                <button type="submit" className="button primary" disabled={busy}>
                  {t('common.save')}
                </button>
                <button type="button" className="button" onClick={() => { setDialog('upload'); }}>
                  {t('evidence.add')}
                </button>
                <button type="button" className="button" onClick={() => { setDialog('link'); }}>
                  {t('evidence.link')}
                </button>
                <button type="button" className="button" onClick={() => { setDialog('risk'); }}>
                  {t('risk.fromControl')}
                </button>
              </div>
            </Form>
          ) : (
            <>
              {error && <Alert>{text(error)}</Alert>}
              <p className="prewrap">{item.notes || t('assessment.noNotes')}</p>
            </>
          )}
          {item.evidence.length > 0 && (
            <>
              <h4>{t('nav.evidence')}</h4>
              <ul className="rows">
                {item.evidence.map((e) => (
                  <li key={e.id}>
                    <div>
                      <Link to={org.page(`evidence/${e.id}`)}>{e.title}</Link>
                      {e.expiresOn && <span className="small">{t(e.expired ? 'evidence.expiredOn' : 'evidence.validUntil', { date: date(e.expiresOn) })}</span>}
                    </div>
                    {editable && (
                      <button type="button" className="button small" disabled={busy} aria-label={t('evidence.unlinkThis', { title: e.title })} onClick={() => void run(() => call('DELETE', `${path}/evidence/${e.id}`))}>
                        {t('evidence.unlink')}
                      </button>
                    )}
                  </li>
                ))}
              </ul>
            </>
          )}
          {item.riskIds.length > 0 && (
            <p>
              {t('nav.risks')}:{' '}
              {item.riskIds.map((id, i) => (
                <span key={id}>
                  {i > 0 && ', '}
                  <Link to={org.page(`risks/${id}`)}>{t('risk.open', { n: i + 1 })}</Link>
                </span>
              ))}
            </p>
          )}
          <p className="small">
            {item.assessedAt && `${t('assessment.assessedBy', { name: item.assessedBy ?? '–', time: time(item.assessedAt) })} `}
            <button type="button" className="link" aria-expanded={history} onClick={() => { setHistory(!history); }}>
              {t('assessment.history')}
            </button>
          </p>
          {history && <History assessment={assessment.id} item={item.id} />}
        </div>
      )}
      {dialog === 'link' && <EvidencePicker not={item.evidence.map((e) => e.id)} onClose={() => { setDialog(null); }} onPick={(id) => call('POST', `${path}/evidence`, { evidenceId: id })} />}
      {dialog === 'upload' && info.data && (
        <FormDialog title={t('evidence.add')} submit={t('common.upload')} done={t('evidence.added')} onClose={() => { setDialog(null); }} onSave={(v) => call('POST', org.api('evidence'), uploadForm(v, { itemId: item.id }))}>
          <UploadFields maxBytes={info.data.maxUploadBytes} />
        </FormDialog>
      )}
      {dialog === 'risk' && (
        <NewRiskDialog
          itemId={item.id}
          start={{ title: item.title, description: item.notes, remediation: item.guidance, categoryId: categories.data?.find((c) => c.key === item.categoryKey)?.id, likelihood: 3, impact: Math.min(5, item.weight + 2) }}
          onClose={() => { setDialog(null); }}
        />
      )}
    </li>
  );
}

function Content({ data }: { data: AssessmentView }) {
  const { t, percent, date } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const filters = useFilters();
  const options = useOptions();
  const toast = useToast();
  const { run, busy, error } = useChange();
  const { error: text } = useText();
  const [dialog, setDialog] = useState<'edit' | 'delete' | 'complete' | 'reopen' | null>(null);
  const path = org.api(`assessments/${data.id}`);
  const locked = data.status === 'completed';
  const assessed = data.items.filter((i) => i.result !== 'notAssessed').length;
  const search = filters.get('search').toLowerCase();
  const items = data.items.filter(
    (i) =>
      (!filters.get('category') || i.categoryKey === filters.get('category')) &&
      (!filters.get('result') || i.result === filters.get('result')) &&
      (!search || `${i.code} ${i.title} ${i.notes}`.toLowerCase().includes(search)),
  );
  const categories = [...new Map(data.items.map((i) => [i.categoryKey, i.categoryName]))];
  const status = (value: string, done: string) =>
    run(() => call('POST', `${path}/status`, { status: value })).then((result) => {
      if (result) toast(done);
    });
  return (
    <Page
      title={data.title}
      back={{ to: org.page('assessments'), label: t('nav.assessments') }}
      intro={
        <>
          <AssessmentStatusBadge value={data.status} /> {data.templateName} (v{data.templateVersion})
        </>
      }
      actions={
        <>
          {data.status === 'inProgress' && org.can('contribute') && (
            <button type="button" className="button" disabled={busy} onClick={() => void status('inReview', t('assessment.submitted'))}>
              {t('assessment.submit')}
            </button>
          )}
          {data.status !== 'completed' && org.can('audit') && (
            <button type="button" className="button primary" onClick={() => { setDialog('complete'); }}>
              {t('assessment.complete')}
            </button>
          )}
          {data.status === 'inReview' && org.can('audit') && (
            <button type="button" className="button" disabled={busy} onClick={() => void status('inProgress', t('assessment.returned'))}>
              {t('assessment.return')}
            </button>
          )}
          {locked && org.can('manage') && (
            <button type="button" className="button" onClick={() => { setDialog('reopen'); }}>
              {t('assessment.reopen')}
            </button>
          )}
          <Link className="button" to={org.page(`reports?assessment=${data.id}`)}>
            {t('nav.reports')}
          </Link>
          {org.can('audit') && !locked && (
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
      <div className="grid two-one">
        <Card title={t('assessment.controls')}>
          <div className="filters">
            <SearchBox filters={filters} label={t('assessment.searchControls')} />
            <FilterSelect filters={filters} name="category" label={t('filter.anyCategory')} options={categories.map(([value, label]) => ({ value, label }))} />
            <FilterSelect filters={filters} name="result" label={t('filter.anyResult')} options={options('result', Results)} />
          </div>
          {items.length === 0 && <p className="nothing">{t('common.nothingFound')}</p>}
          {categories
            .map(([key, name]) => ({ key, name, rows: items.filter((i) => i.categoryKey === key) }))
            .filter((c) => c.rows.length > 0)
            .map((c) => (
              <section key={c.key} className="control-group">
                <h3>{c.name}</h3>
                <ul className="controls">
                  {c.rows.map((i) => (
                    <Control key={i.id} item={i} assessment={data} locked={locked} />
                  ))}
                </ul>
              </section>
            ))}
        </Card>
        <Card title={t('common.details')}>
          <dl>
            <dt>{t('common.score')}</dt>
            <dd className="big">{percent(data.score)}</dd>
            <dt>{t('assessment.progress')}</dt>
            <dd>
              {assessed} / {data.items.length}
              <Meter value={assessed} max={data.items.length} label={t('assessment.progress')} />
            </dd>
            <dt>{t('assessment.lead')}</dt>
            <dd>{data.lead?.name ?? '–'}</dd>
            <dt>{t('common.dueOn')}</dt>
            <dd>
              <Due date={data.dueOn} overdue={data.overdue} />
            </dd>
            <dt>{t('common.createdAt')}</dt>
            <dd>{date(data.createdAt)}</dd>
            {data.completedAt && (
              <>
                <dt>{t('assessment.completedAt')}</dt>
                <dd>
                  {date(data.completedAt)} {data.completedBy && `(${data.completedBy})`}
                </dd>
              </>
            )}
            <dt>{t('assessment.scope')}</dt>
            <dd className="prewrap">{data.scope || '–'}</dd>
            <dt>{t('assessment.summary')}</dt>
            <dd className="prewrap">{data.summary || '–'}</dd>
          </dl>
          <ul className="counts">
            {Results.map((r) => (
              <li key={r}>
                <ResultBadge value={r} /> {data.items.filter((i) => i.result === r).length}
              </li>
            ))}
          </ul>
        </Card>
      </div>
      {dialog === 'edit' && (
        <FormDialog
          title={t('assessment.edit')}
          submit={t('common.save')}
          done={t('common.saved')}
          onClose={() => { setDialog(null); }}
          onSave={(v) => call('PUT', path, { title: v.text('title'), scope: v.optional('scope'), summary: v.optional('summary'), leadId: v.optional('leadId'), dueOn: v.optional('dueOn'), rowVersion: data.rowVersion })}
        >
          <Input name="title" label={t('common.title')} defaultValue={data.title} maxLength={200} required wide />
          <PersonSelect name="leadId" label={t('assessment.lead')} value={data.lead?.id} />
          <Input name="dueOn" type="date" label={t('common.dueOn')} defaultValue={data.dueOn ?? ''} />
          <TextArea name="scope" label={t('assessment.scope')} hint={t('assessment.scopeHint')} defaultValue={data.scope} maxLength={2000} />
          <TextArea name="summary" label={t('assessment.summary')} hint={t('assessment.summaryHint')} defaultValue={data.summary} rows={6} maxLength={8000} />
        </FormDialog>
      )}
      {dialog === 'complete' && (
        <ConfirmDialog safe title={t('assessment.complete')} text={t('assessment.completeText')} submit={t('assessment.complete')} done={t('assessment.completed')} onClose={() => { setDialog(null); }} onSave={() => call('POST', `${path}/status`, { status: 'completed' })} />
      )}
      {dialog === 'reopen' && (
        <ConfirmDialog safe title={t('assessment.reopen')} text={t('assessment.reopenText')} submit={t('assessment.reopen')} done={t('assessment.reopened')} onClose={() => { setDialog(null); }} onSave={() => call('POST', `${path}/status`, { status: 'inProgress' })} />
      )}
      {dialog === 'delete' && (
        <ConfirmDialog
          title={t('assessment.delete')}
          text={t('assessment.deleteText', { title: data.title })}
          submit={t('common.delete')}
          done={t('common.deleted')}
          onClose={() => { setDialog(null); }}
          onSave={() => call('DELETE', path)}
          onDone={() => void navigate(org.page('assessments'))}
        />
      )}
    </Page>
  );
}

export default function Assessment() {
  const { id } = useParams();
  const org = useOrg();
  const query = useApi<AssessmentView>(org.api(`assessments/${id ?? ''}`));
  return <Loaded query={query}>{(data) => <Content data={data} />}</Loaded>;
}
