import { Link } from 'react-router';
import { useApi, withQuery } from '../api/client';
import type { PagedOfActionView, Person } from '../api/types';
import { useText } from '../i18n';
import { useMe, useOrg } from '../session';
import { Due, Empty, FilterCheck, FilterSelect, List, Loaded, NothingFound, Page, Pager, PersonName, SearchBox, SeverityBadge, useFilters, useOptions } from '../ui';
import { ExportButton } from './ActionExport';
import { ActionButtons, ActionStatusBadge } from './Risk';

export default function Actions() {
  const { t } = useText();
  const org = useOrg();
  const me = useMe();
  const filters = useFilters();
  const options = useOptions();
  const people = useApi<Person[]>(org.api('people'));
  const names = ['search', 'status', 'open', 'assigneeId', 'overdue', 'sort', 'descending', 'page'];
  const query = useApi<PagedOfActionView>(withQuery(org.api('actions'), Object.fromEntries(names.map((n) => [n, filters.get(n)]))), true);
  const own = filters.get('assigneeId') === me.id;
  return (
    <Page
      title={t('nav.actions')}
      intro={t('action.intro')}
      actions={org.can('contribute') && <ExportButton query={Object.fromEntries(['search', 'status', 'assigneeId', 'overdue'].map((n) => [n, filters.get(n)]))} />}
    >
      <div className="filters">
        <SearchBox filters={filters} label={t('action.search')} />
        <FilterSelect filters={filters} name="status" label={t('filter.anyStatus')} options={options('actionStatus', ['open', 'inProgress', 'done', 'verified'])} />
        <FilterSelect filters={filters} name="assigneeId" label={t('filter.anyAssignee')} options={(people.data ?? []).map((p) => ({ value: p.id, label: p.name }))} />
        <button type="button" className="button" aria-pressed={own} onClick={() => { filters.set({ assigneeId: own ? null : me.id }); }}>
          {t('action.mine')}
        </button>
        <FilterCheck filters={filters} name="open" label={t('filter.open')} />
        <FilterCheck filters={filters} name="overdue" label={t('filter.overdue')} />
      </div>
      <Loaded query={query}>
        {(page) =>
          page.items.length > 0 ? (
            <>
              <List
                label={t('nav.actions')}
                filters={filters}
                defaultSort={{ sort: 'dueOn', down: false }}
                rows={page.items}
                id={(a) => a.id}
                columns={[
                  {
                    label: t('common.title'),
                    sort: 'title',
                    render: (a) => (
                      <>
                        {a.title}
                        <span className="small">
                          <Link to={org.page(`risks/${a.riskId}`)}>
                            R-{a.riskNumber} {a.riskTitle}
                          </Link>
                        </span>
                      </>
                    ),
                  },
                  { label: t('common.severity'), sort: 'score', down: true, render: (a) => <SeverityBadge value={a.severity} /> },
                  { label: t('common.status'), render: (a) => <ActionStatusBadge value={a.status} /> },
                  { label: t('action.assignee'), render: (a) => <PersonName person={a.assignee} /> },
                  { label: t('common.dueOn'), sort: 'dueOn', render: (a) => <Due date={a.dueOn} overdue={a.overdue} /> },
                  { label: t('common.actions'), render: (a) => <ActionButtons action={a} mayWork={org.can('audit') || (org.can('contribute') && a.assignee?.id === me.id)} /> },
                ]}
              />
              <Pager page={page} filters={filters} />
            </>
          ) : filters.any ? (
            <NothingFound filters={filters} />
          ) : (
            <Empty icon="action" title={t('action.none')} action={<Link className="button" to={org.page('risks')}>{t('nav.risks')}</Link>}>
              {t('action.noneText')}
            </Empty>
          )
        }
      </Loaded>
    </Page>
  );
}
