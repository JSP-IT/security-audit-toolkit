import { Link } from 'react-router';
import { useApi, withQuery } from '../api/client';
import type { AdapterView, PagedOfImportRow } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Badge, Empty, FilterSelect, Icon, List, Loaded, NothingFound, Page, Pager, useFilters, useOptions } from '../ui';

export function Outcome({ value }: { value: string }) {
  const { tk } = useText();
  return <Badge kind={value === 'pass' ? 'good' : value === 'fail' ? 'bad' : 'warning'}>{tk('outcome', value)}</Badge>;
}

export default function Imports() {
  const { t, tk, time } = useText();
  const org = useOrg();
  const filters = useFilters();
  const options = useOptions();
  const adapters = useApi<AdapterView[]>(org.api('imports/adapters'));
  const query = useApi<PagedOfImportRow>(withQuery(org.api('imports'), { adapter: filters.get('adapter'), page: filters.get('page') }), true);
  const add = org.can('contribute') && (
    <Link className="button primary" to={org.page('imports/new')}>
      <Icon name="plus" /> {t('import.new')}
    </Link>
  );
  return (
    <Page title={t('nav.imports')} actions={add} intro={t('import.intro')}>
      <div className="filters">
        <FilterSelect filters={filters} name="adapter" label={t('import.anyAdapter')} options={options('adapter', (adapters.data ?? []).map((a) => a.key))} />
      </div>
      <Loaded query={query}>
        {(page) =>
          page.items.length > 0 ? (
            <>
              <List
                label={t('nav.imports')}
                rows={page.items}
                id={(i) => i.id}
                columns={[
                  {
                    label: t('import.report'),
                    render: (i) => (
                      <>
                        <Link to={org.page(`imports/${i.id}`)}>{tk('adapter', i.adapter)}</Link>
                        <span className="small">{i.fileName}</span>
                      </>
                    ),
                  },
                  { label: t('import.outcome'), render: (i) => <Outcome value={i.outcome} /> },
                  {
                    label: t('import.findings'),
                    render: (i) => (
                      <>
                        {i.findings} {i.newFindings > 0 && <Badge kind="info">{t('import.newFindings', { n: i.newFindings })}</Badge>}
                      </>
                    ),
                  },
                  { label: t('import.importedBy'), render: (i) => i.importedBy ?? '–' },
                  { label: t('import.importedAt'), render: (i) => time(i.importedAt) },
                ]}
              />
              <Pager page={page} filters={filters} />
            </>
          ) : filters.any ? (
            <NothingFound filters={filters} />
          ) : (
            <Empty icon="import" title={t('import.none')} action={add}>
              {t('import.noneText')}
            </Empty>
          )
        }
      </Loaded>
    </Page>
  );
}
