import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { useApi, withQuery } from '../api/client';
import type { CategoryView, MatrixCell, PagedOfRiskRow, Person, RiskStatus } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Badge, Card, Due, Empty, FilterCheck, FilterSelect, Icon, List, Loaded, NothingFound, Page, Pager, PersonName, SearchBox, SeverityBadge, useFilters, useOptions } from '../ui';
import { NewRiskDialog, Severities, severityOf, useSettings, useSteps } from './parts';

export const RiskStatuses = ['open', 'inTreatment', 'pendingVerification', 'accepted', 'closed'] as const;

export function RiskStatusBadge({ value }: { value: RiskStatus }) {
  const { tk } = useText();
  const kind = { open: 'neutral', inTreatment: 'info', pendingVerification: 'warning', accepted: 'neutral', closed: 'good' } as const;
  return <Badge kind={kind[value]}>{tk('riskStatus', value)}</Badge>;
}

/** Open risks by likelihood and impact. A cell opens its risks in the list below. */
function Matrix({ cells }: { cells: MatrixCell[] }) {
  const { t, tk } = useText();
  const org = useOrg();
  const settings = useSettings();
  const steps = useSteps();
  return (
    <Card title={t('risk.matrix')}>
      <p className="hint">{t('risk.matrixHint')}</p>
      <div className="table-frame plain">
        <table className="matrix">
          <caption className="sr-only">{t('risk.matrix')}</caption>
          <thead>
            <tr>
              <th scope="col">
                {t('risk.likelihood')} \ {t('risk.impact')}
              </th>
              {steps.impact.map((name, i) => (
                <th key={name} scope="col">
                  {i + 1} {name}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {[5, 4, 3, 2, 1].map((likelihood) => (
              <tr key={likelihood}>
                <th scope="row">
                  {likelihood} {steps.likelihood[likelihood - 1]}
                </th>
                {[1, 2, 3, 4, 5].map((impact) => {
                  const count = cells.find((c) => c.likelihood === likelihood && c.impact === impact)?.count ?? 0;
                  const severity = severityOf(likelihood * impact, settings);
                  return (
                    <td key={impact} className={`cell ${severity}`}>
                      <span className="cell-name">{tk('severity', severity)}</span>
                      {count > 0 && (
                        <Link to={org.page(`risks?open=true&likelihood=${likelihood}&impact=${impact}`)} aria-label={t('risk.cell', { n: count, likelihood, impact, severity: tk('severity', severity) })}>
                          {count}
                        </Link>
                      )}
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </Card>
  );
}

export default function Risks() {
  const { t } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const filters = useFilters();
  const options = useOptions();
  const names = ['search', 'status', 'open', 'severity', 'likelihood', 'impact', 'categoryId', 'ownerId', 'overdue', 'sort', 'descending', 'page'];
  const query = useApi<PagedOfRiskRow>(withQuery(org.api('risks'), Object.fromEntries(names.map((n) => [n, filters.get(n)]))), true);
  const matrix = useApi<MatrixCell[]>(org.api('risks/matrix'));
  const people = useApi<Person[]>(org.api('people'));
  const categories = useApi<CategoryView[]>(org.api('categories'));
  const [open, setOpen] = useState(false);
  const add = org.can('contribute') && (
    <button type="button" className="button primary" onClick={() => { setOpen(true); }}>
      <Icon name="plus" /> {t('risk.new')}
    </button>
  );
  const cell = filters.get('likelihood') && filters.get('impact');
  return (
    <Page title={t('nav.risks')} actions={add}>
      {matrix.data && matrix.data.length > 0 && <Matrix cells={matrix.data} />}
      <div className="filters">
        <SearchBox filters={filters} label={t('risk.search')} />
        <FilterSelect filters={filters} name="severity" label={t('filter.anySeverity')} options={options('severity', Severities)} />
        <FilterSelect filters={filters} name="status" label={t('filter.anyStatus')} options={options('riskStatus', RiskStatuses)} />
        <FilterSelect filters={filters} name="categoryId" label={t('filter.anyCategory')} options={(categories.data ?? []).map((c) => ({ value: c.id, label: c.name }))} />
        <FilterSelect filters={filters} name="ownerId" label={t('filter.anyOwner')} options={(people.data ?? []).map((p) => ({ value: p.id, label: p.name }))} />
        <FilterCheck filters={filters} name="open" label={t('filter.open')} />
        <FilterCheck filters={filters} name="overdue" label={t('filter.overdue')} />
        {cell && (
          <button type="button" className="chip" onClick={() => { filters.set({ likelihood: null, impact: null }); }}>
            {t('risk.likelihood')} {filters.get('likelihood')}, {t('risk.impact')} {filters.get('impact')} <Icon name="close" size={14} />
            <span className="sr-only">{t('common.clearFilters')}</span>
          </button>
        )}
      </div>
      <Loaded query={query}>
        {(page) =>
          page.items.length > 0 ? (
            <>
              <List
                label={t('nav.risks')}
                filters={filters}
                defaultSort={{ sort: 'score', down: true }}
                rows={page.items}
                id={(r) => r.id}
                columns={[
                  { label: t('risk.number'), sort: 'number', render: (r) => `R-${r.number}` },
                  {
                    label: t('common.title'),
                    sort: 'title',
                    render: (r) => (
                      <>
                        <Link to={org.page(`risks/${r.id}`)}>{r.title}</Link>
                        {r.category && <span className="small">{r.category}</span>}
                      </>
                    ),
                  },
                  {
                    label: t('common.severity'),
                    sort: 'score',
                    down: true,
                    render: (r) => (
                      <span className="nowrap">
                        <SeverityBadge value={r.severity} /> {r.score}
                      </span>
                    ),
                  },
                  { label: t('common.status'), render: (r) => <RiskStatusBadge value={r.status} /> },
                  { label: t('common.owner'), render: (r) => <PersonName person={r.owner} /> },
                  { label: t('common.dueOn'), sort: 'dueOn', render: (r) => <Due date={r.dueOn} overdue={r.overdue} /> },
                  { label: t('nav.actions'), align: 'right', render: (r) => (r.actions === 0 ? '–' : `${r.actions - r.openActions}/${r.actions}`) },
                ]}
              />
              <Pager page={page} filters={filters} />
            </>
          ) : filters.any ? (
            <NothingFound filters={filters} />
          ) : (
            <Empty icon="risk" title={t('risk.none')} action={add}>
              {t('risk.noneText')}
            </Empty>
          )
        }
      </Loaded>
      {open && <NewRiskDialog onClose={() => { setOpen(false); }} onDone={(id) => void navigate(org.page(`risks/${id}`))} />}
    </Page>
  );
}
