import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { call, useApi, useChange } from '../api/client';
import type { FindingView, ImportView } from '../api/types';
import { useText } from '../i18n';
import { useMe, useOrg } from '../session';
import { Alert, Badge, Card, ConfirmDialog, Empty, FilterSelect, FormDialog, List, Loaded, Page, SeverityBadge, useFilters, useOptions } from '../ui';
import { Facts, Limits } from './ImportNew';
import { Outcome } from './Imports';
import { RiskFields, riskValues } from './parts';

/** A first suggestion for the numbers, which the person then changes. */
const Suggested = { low: [2, 2], medium: [3, 3], high: [3, 4], critical: [4, 5] } as const;

function Content({ data }: { data: ImportView }) {
  const { t, tk, time, error: text } = useText();
  const org = useOrg();
  const me = useMe();
  const navigate = useNavigate();
  const filters = useFilters();
  const options = useOptions();
  const { run, busy, error } = useChange();
  const [risk, setRisk] = useState<FindingView | null>(null);
  const [remove, setRemove] = useState(false);
  const path = org.api(`imports/${data.id}`);
  const rows = data.findings.filter((f) => (!filters.get('status') || f.status === filters.get('status')) && (!filters.get('severity') || f.severity === filters.get('severity')));
  const set = (f: FindingView, status: string) => void run(() => call('PUT', `${path}/findings/${f.id ?? ''}`, { status }));
  return (
    <Page
      title={tk('adapter', data.adapter)}
      back={{ to: org.page('imports'), label: t('nav.imports') }}
      intro={
        <>
          <Outcome value={data.outcome} /> {data.fileName}
        </>
      }
      actions={
        org.can('audit') && (
          <button type="button" className="button danger-outline" onClick={() => { setRemove(true); }}>
            {t('common.delete')}
          </button>
        )
      }
    >
      {error && <Alert>{text(error)}</Alert>}
      <Card title={t('import.report')}>
        <Limits adapter={data.adapter} />
        <Facts facts={data.facts} />
        <p className="small">
          {data.formatVersion === 'unversioned' ? t('import.unversioned') : t('import.version', { version: data.formatVersion })}
          {data.toolVersion && ` · ${t('import.toolVersion', { version: data.toolVersion })}`} · {time(data.importedAt)} · {data.importedBy ?? '–'}
        </p>
        {data.evidenceId && (
          <p>
            {t('import.asEvidence')} <Link to={org.page(`evidence/${data.evidenceId}`)}>{data.evidenceTitle}</Link>
          </p>
        )}
      </Card>
      <Card title={t('import.findingsCount', { n: data.findings.length })}>
        {data.findings.length === 0 ? (
          <Empty icon="check" title={t('import.noFindings')}>
            {t(data.outcome === 'pass' ? 'import.noFindingsText' : 'import.noFindingsPartly')}
          </Empty>
        ) : (
          <>
            <div className="filters">
              <FilterSelect filters={filters} name="severity" label={t('filter.anySeverity')} options={options('severity', ['critical', 'high', 'medium', 'low'])} />
              <FilterSelect filters={filters} name="status" label={t('filter.anyStatus')} options={options('findingStatus', ['new', 'riskCreated', 'dismissed'])} />
            </div>
            {rows.length === 0 && <p className="nothing">{t('common.nothingFound')}</p>}
            {rows.length > 0 && (
              <List
                label={t('import.findings')}
                rows={rows}
                id={(f) => f.id ?? f.title}
                columns={[
                  { label: t('common.severity'), render: (f) => <SeverityBadge value={f.severity} /> },
                  {
                    label: t('import.finding'),
                    render: (f) => (
                      <>
                        {f.title}
                        <span className="small">{f.detail}</span>
                      </>
                    ),
                  },
                  { label: t('common.status'), render: (f) => (f.riskId ? <Link to={org.page(`risks/${f.riskId}`)}>{tk('findingStatus', f.status)}</Link> : <Badge kind={f.status === 'new' ? 'info' : 'neutral'}>{tk('findingStatus', f.status)}</Badge>) },
                  {
                    label: t('common.actions'),
                    render: (f) =>
                      org.can('contribute') && (
                        <span className="buttons">
                          {f.status === 'new' && (
                            <>
                              <button type="button" className="button small primary" aria-label={t('import.riskOf', { title: f.title })} onClick={() => { setRisk(f); }}>
                                {t('import.createRisk')}
                              </button>
                              <button type="button" className="button small" disabled={busy} aria-label={t('import.dismissOf', { title: f.title })} onClick={() => { set(f, 'dismissed'); }}>
                                {t('import.dismiss')}
                              </button>
                            </>
                          )}
                          {f.status === 'dismissed' && (
                            <button type="button" className="button small" disabled={busy} aria-label={t('import.restoreOf', { title: f.title })} onClick={() => { set(f, 'new'); }}>
                              {t('import.restore')}
                            </button>
                          )}
                        </span>
                      ),
                  },
                ]}
              />
            )}
          </>
        )}
      </Card>
      {risk && (
        <FormDialog
          wide
          title={t('risk.new')}
          submit={t('common.create')}
          done={t('risk.created')}
          onClose={() => { setRisk(null); }}
          onSave={(v) => {
            return call('POST', `${path}/findings/${risk.id ?? ''}/risk`, { ...riskValues(v), categoryId: undefined });
          }}
        >
          <RiskFields category={false} start={{ title: risk.title, description: risk.detail, likelihood: Suggested[risk.severity][0], impact: Suggested[risk.severity][1], ownerId: me.id }} />
        </FormDialog>
      )}
      {remove && (
        <ConfirmDialog title={t('import.delete')} text={t('import.deleteText')} submit={t('common.delete')} done={t('common.deleted')} onClose={() => { setRemove(false); }} onSave={() => call('DELETE', path)} onDone={() => void navigate(org.page('imports'))} />
      )}
    </Page>
  );
}

export default function ImportDetail() {
  const { id } = useParams();
  const org = useOrg();
  const query = useApi<ImportView>(org.api(`imports/${id ?? ''}`));
  return <Loaded query={query}>{(data) => <Content data={data} />}</Loaded>;
}
