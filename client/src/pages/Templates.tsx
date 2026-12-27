import { useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { call, useApi, useChange, withQuery } from '../api/client';
import type { Created, TemplateRow } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Badge, Empty, FilterCheck, Icon, List, Loaded, Page, Tabs, useFilters, useToast } from '../ui';

export function TemplateTabs() {
  const { t } = useText();
  const org = useOrg();
  return (
    <Tabs
      items={[
        { to: org.page('templates'), label: t('nav.templates') },
        { to: org.page('schedules'), label: t('nav.schedules') },
      ]}
    />
  );
}

export default function Templates() {
  const { t, date, error: text } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const filters = useFilters();
  const toast = useToast();
  const query = useApi<TemplateRow[]>(withQuery(org.api('templates'), { archived: filters.get('archived') }), true);
  const { run, busy, error } = useChange();
  const [bad, setBad] = useState(false);
  const file = useRef<HTMLInputElement>(null);
  const read = async (chosen: File) => {
    setBad(false);
    let content: unknown;
    try {
      content = JSON.parse(await chosen.text());
    } catch {
      setBad(true);
      return;
    }
    const result = await run(() => call<Created>('POST', org.api('templates/file'), content));
    if (!result) return;
    toast(t('template.imported'));
    void navigate(org.page(`templates/${result.value.id}`));
  };
  return (
    <Page
      title={t('nav.templates')}
      intro={t('template.intro')}
      actions={
        org.can('audit') && (
          <>
            <Link className="button primary" to={org.page('templates/new')}>
              <Icon name="plus" /> {t('template.new')}
            </Link>
            <button type="button" className="button" disabled={busy} onClick={() => file.current?.click()}>
              {t('template.import')}
            </button>
            <input
              ref={file}
              type="file"
              hidden
              accept=".json"
              aria-label={t('template.import')}
              onChange={(e) => {
                const chosen = e.target.files?.[0];
                if (chosen) void read(chosen);
                e.target.value = '';
              }}
            />
          </>
        )
      }
    >
      <TemplateTabs />
      {error && <Alert>{text(error)}</Alert>}
      {bad && <Alert>{t('template.notJson')}</Alert>}
      <div className="filters">
        <FilterCheck filters={filters} name="archived" label={t('template.showArchived')} />
      </div>
      <Loaded query={query}>
        {(rows) =>
          rows.length === 0 ? (
            <Empty icon="template" title={t('template.none')}>
              {t('template.noneText')}
            </Empty>
          ) : (
            <List
              label={t('nav.templates')}
              rows={rows}
              id={(x) => x.id}
              columns={[
                {
                  label: t('common.name'),
                  render: (x) => (
                    <>
                      <Link to={org.page(`templates/${x.id}`)}>{x.name}</Link> {x.archived && <Badge>{t('template.archived')}</Badge>}
                      <span className="small">{x.description}</span>
                    </>
                  ),
                },
                { label: t('assessment.controls'), align: 'right', render: (x) => x.controls },
                { label: t('template.version'), align: 'right', render: (x) => x.version },
                { label: t('template.updatedAt'), render: (x) => date(x.updatedAt) },
              ]}
            />
          )
        }
      </Loaded>
    </Page>
  );
}
