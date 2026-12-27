import { Link, useNavigate } from 'react-router';
import { call, useApi, useChange } from '../api/client';
import type { Dashboard as Data } from '../api/types';
import { CategoryChart, ChartCard, Meter, RiskChart, ScoreChart, SeverityChart } from '../charts';
import { useText, type Key } from '../i18n';
import { useOrg } from '../session';
import { Badge, Card, Due, Icon, Loaded, Page, type IconName } from '../ui';

function Tile({ label, value, note, alarm, to, icon, children }: { label: string; value: string; note?: string; alarm?: boolean; to: string; icon: IconName; children?: React.ReactNode }) {
  return (
    <Link className="tile" to={to}>
      <span className="tile-label">
        <Icon name={icon} size={16} /> {label}
      </span>
      <strong>{value}</strong>
      {children}
      {note && (
        <span className={alarm ? 'overdue' : 'small'}>
          {alarm && <Icon name="risk" size={14} />} {note}
        </span>
      )}
    </Link>
  );
}

/** The first steps of a new organisation. Each step marks itself done from the data. */
function Onboarding({ data }: { data: Data }) {
  const { t } = useText();
  const org = useOrg();
  const { run, busy } = useChange();
  const o = data.onboarding;
  const steps: { done: boolean; key: string; to: string; show: boolean }[] = [
    { done: o.members, key: 'members', to: 'settings/members', show: org.can('manage') },
    { done: o.assessment, key: 'assessment', to: 'assessments?new=true', show: org.can('audit') },
    { done: o.evidence, key: 'evidence', to: 'evidence', show: true },
    { done: o.risk, key: 'risk', to: 'risks', show: true },
    { done: o.report, key: 'report', to: 'reports', show: true },
  ];
  const shown = steps.filter((s) => s.show);
  if (o.dismissed || !org.can('contribute') || shown.every((s) => s.done)) return null;
  const next = shown.find((s) => !s.done);
  return (
    <Card
      className="onboarding"
      title={t('onboarding.title')}
      actions={
        org.can('manage') && (
          <button type="button" className="button small" disabled={busy} onClick={() => void run(() => call('POST', org.api('onboarding/dismiss')))}>
            {t('onboarding.dismiss')}
          </button>
        )
      }
    >
      <p className="hint">{t('onboarding.progress', { done: shown.filter((s) => s.done).length, all: shown.length })}</p>
      <ol>
        {shown.map((s) => (
          <li key={s.key} className={s.done ? 'done' : s === next ? 'next' : undefined}>
            <Icon name={s.done ? 'check' : 'circle'} />
            <div>
              <Link to={org.page(s.to)}>{t(`onboarding.${s.key}` as Key)}</Link>
              {s.done && <span className="sr-only"> ({t('onboarding.done')})</span>}
              <p className="hint">{t(`onboarding.${s.key}Text` as Key)}</p>
            </div>
          </li>
        ))}
      </ol>
    </Card>
  );
}

function Content({ data }: { data: Data }) {
  const { t, tk, percent, date, month, number } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const { latest } = data;
  const open = data.risks.reduce((sum, r) => sum + r.count, 0);
  const critical = data.risks.find((r) => r.severity === 'critical')?.count ?? 0;
  const change = latest?.score != null && latest.previous != null ? latest.score - latest.previous : null;
  const links = { assessment: 'assessments', action: 'risks', evidence: 'evidence' } as Record<string, string>;
  const parts = ['met', 'partial', 'notMet', 'notAssessed', 'notApplicable'] as const;
  return (
    <>
      <Onboarding data={data} />
      <div className="tiles">
        <Tile
          icon="assessment"
          label={t('dashboard.score')}
          value={percent(latest?.score)}
          to={latest ? org.page(`assessments/${latest.id}`) : org.page('assessments')}
          note={change === null ? (latest ? latest.title : t('dashboard.noAssessment')) : t(change >= 0 ? 'dashboard.better' : 'dashboard.worse', { change: number(Math.abs(change)) })}
        />
        <Tile icon="risk" label={t('dashboard.openRisks')} value={number(open)} to={org.page('risks?open=true')} note={critical > 0 ? t('dashboard.critical', { n: critical }) : t('dashboard.noCritical')} alarm={critical > 0} />
        <Tile
          icon="action"
          label={t('dashboard.openActions')}
          value={number(data.openActions)}
          to={org.page('actions?open=true')}
          note={data.overdueActions > 0 ? t('dashboard.overdue', { n: data.overdueActions }) : t('dashboard.noOverdue')}
          alarm={data.overdueActions > 0}
        />
        <Tile
          icon="calendar"
          label={t('dashboard.openAssessments')}
          value={number(data.openAssessments)}
          to={org.page(data.overdueAssessments > 0 ? 'assessments?overdue=true' : 'assessments')}
          note={data.overdueAssessments > 0 ? t('dashboard.overdue', { n: data.overdueAssessments }) : t('dashboard.noOverdue')}
          alarm={data.overdueAssessments > 0}
        />
        <Tile
          icon="evidence"
          label={t('dashboard.evidence')}
          value={data.evidence.required === 0 ? '–' : percent(Math.round((data.evidence.covered / data.evidence.required) * 100))}
          to={org.page(data.expiredEvidence > 0 ? 'evidence?state=expired' : 'evidence')}
          note={data.expiredEvidence > 0 ? t('dashboard.expired', { n: data.expiredEvidence }) : t('dashboard.covered', { covered: data.evidence.covered, required: data.evidence.required })}
          alarm={data.expiredEvidence > 0}
        >
          <Meter value={data.evidence.covered} max={data.evidence.required} label={t('dashboard.covered', { covered: data.evidence.covered, required: data.evidence.required })} />
        </Tile>
      </div>
      {(data.pendingVerification > 0 || data.newFindings > 0 || data.expiringEvidence > 0) && (
        <p className="notes">
          {data.pendingVerification > 0 && <Link to={org.page('risks?status=pendingVerification')}>{t('dashboard.pending', { n: data.pendingVerification })}</Link>}
          {data.newFindings > 0 && <Link to={org.page('imports')}>{t('dashboard.findings', { n: data.newFindings })}</Link>}
          {data.expiringEvidence > 0 && <Link to={org.page('evidence?state=expiring')}>{t('dashboard.expiring', { n: data.expiringEvidence })}</Link>}
        </p>
      )}
      <div className="grid">
        <ChartCard title={t('chart.scores')} hint={t('chart.scoresHint')} head={[t('common.title'), t('assessment.completedAt'), t('common.score')]} rows={data.scores.map((s) => [s.title, date(s.completedAt), percent(s.score)])}>
          <ScoreChart points={data.scores} onOpen={(p) => void navigate(org.page(`assessments/${p.assessmentId}`))} />
        </ChartCard>
        <ChartCard title={t('chart.severity')} hint={t('chart.severityHint')} head={[t('common.severity'), t('chart.openRisks')]} rows={open === 0 ? [] : data.risks.map((r) => [tk('severity', r.severity), r.count])}>
          <SeverityChart counts={data.risks.toReversed()} to={(s) => org.page(`risks?open=true&severity=${s}`)} />
        </ChartCard>
        <ChartCard
          className="tall"
          title={t('chart.categories')}
          hint={latest ? latest.title : undefined}
          head={[t('common.category'), ...parts.map((p) => tk('result', p)), t('common.score')]}
          rows={latest ? data.categories.map((c) => [c.name, ...parts.map((p) => c[p]), percent(c.score)]) : []}
        >
          <CategoryChart categories={data.categories} to={(key) => org.page(`assessments/${latest?.id ?? ''}?category=${key}`)} />
        </ChartCard>
        <ChartCard
          title={t('chart.riskMonths')}
          head={[t('chart.month'), t('chart.openRisks'), t('chart.closedRisks')]}
          rows={data.riskMonths.every((m) => m.open + m.closed === 0) ? [] : data.riskMonths.map((m) => [month(m.month), m.open, m.closed])}
        >
          <RiskChart months={data.riskMonths} />
        </ChartCard>
        <Card title={t('dashboard.due')}>
          {data.due.length === 0 ? (
            <p className="nothing">{t('dashboard.nothingDue')}</p>
          ) : (
            <ul className="rows">
              {data.due.map((d) => (
                <li key={`${d.kind}-${d.id}-${d.title}`}>
                  <div>
                    <Link to={org.page(`${links[d.kind] ?? ''}/${d.id}`)}>{d.title}</Link>
                    <span className="small">
                      <Badge>{tk('due', d.kind)}</Badge> {d.person}
                    </span>
                  </div>
                  <Due date={d.dueOn} overdue={d.dueOn < new Date().toISOString().slice(0, 10)} />
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
    </>
  );
}

export default function Dashboard() {
  const { t } = useText();
  const org = useOrg();
  const query = useApi<Data>(org.api('dashboard'));
  return (
    <Page title={t('nav.dashboard')} intro={org.name}>
      <Loaded query={query}>{(data) => <Content data={data} />}</Loaded>
    </Page>
  );
}
