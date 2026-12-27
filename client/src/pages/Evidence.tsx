import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { call, useApi, withQuery } from '../api/client';
import type { Created, Info, PagedOfEvidenceRow, Person } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Badge, Empty, FilterSelect, FormDialog, Icon, List, Loaded, NothingFound, Page, Pager, PersonName, SearchBox, useFilters, useOptions } from '../ui';
import { UploadFields, uploadForm } from './parts';

export function EvidenceState({ state, expiresOn }: { state: string; expiresOn: string | null }) {
  const { tk, date } = useText();
  return (
    <>
      <Badge kind={state === 'expired' ? 'bad' : state === 'expiring' ? 'warning' : 'good'}>{tk('evidenceState', state)}</Badge> {expiresOn && <span className="nowrap">{date(expiresOn)}</span>}
    </>
  );
}

export default function Evidence() {
  const { t, date, size } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const filters = useFilters();
  const options = useOptions();
  const info = useApi<Info>('info');
  const people = useApi<Person[]>(org.api('people'));
  const names = ['search', 'state', 'ownerId', 'sort', 'descending', 'page'];
  const query = useApi<PagedOfEvidenceRow>(withQuery(org.api('evidence'), Object.fromEntries(names.map((n) => [n, filters.get(n)]))), true);
  const [open, setOpen] = useState(false);
  const add = org.can('contribute') && (
    <button type="button" className="button primary" onClick={() => { setOpen(true); }}>
      <Icon name="plus" /> {t('evidence.add')}
    </button>
  );
  return (
    <Page title={t('nav.evidence')} actions={add}>
      <div className="filters">
        <SearchBox filters={filters} label={t('evidence.search')} />
        <FilterSelect filters={filters} name="state" label={t('filter.anyValidity')} options={options('evidenceState', ['valid', 'expiring', 'expired'])} />
        <FilterSelect filters={filters} name="ownerId" label={t('filter.anyOwner')} options={(people.data ?? []).map((p) => ({ value: p.id, label: p.name }))} />
      </div>
      <Loaded query={query}>
        {(page) =>
          page.items.length > 0 ? (
            <>
              <List
                label={t('nav.evidence')}
                filters={filters}
                defaultSort={{ sort: 'createdAt', down: true }}
                rows={page.items}
                id={(e) => e.id}
                columns={[
                  {
                    label: t('common.title'),
                    sort: 'title',
                    render: (e) => (
                      <>
                        <Link to={org.page(`evidence/${e.id}`)}>{e.title}</Link>
                        <span className="small">
                          {e.fileName} · {size(e.size)}
                          {e.versions > 1 && ` · ${t('evidence.versionCount', { n: e.versions })}`}
                        </span>
                      </>
                    ),
                  },
                  { label: t('evidence.validity'), sort: 'expiresOn', render: (e) => <EvidenceState state={e.state} expiresOn={e.expiresOn} /> },
                  { label: t('evidence.collectedOn'), sort: 'collectedOn', down: true, render: (e) => date(e.collectedOn) },
                  { label: t('common.owner'), render: (e) => <PersonName person={e.owner} /> },
                  { label: t('evidence.usedIn'), render: (e) => (e.controls + e.risks === 0 ? '–' : t('evidence.links', { controls: e.controls, risks: e.risks })) },
                ]}
              />
              <Pager page={page} filters={filters} />
            </>
          ) : filters.any ? (
            <NothingFound filters={filters} />
          ) : (
            <Empty icon="evidence" title={t('evidence.none')} action={add}>
              {t('evidence.noneText')}
            </Empty>
          )
        }
      </Loaded>
      {open && info.data && (
        <FormDialog
          title={t('evidence.add')}
          submit={t('common.upload')}
          done={t('evidence.added')}
          onClose={() => { setOpen(false); }}
          onSave={(v) => call<Created>('POST', org.api('evidence'), uploadForm(v))}
          onDone={(created) => void navigate(org.page(`evidence/${(created as Created).id}`))}
        >
          <UploadFields maxBytes={info.data.maxUploadBytes} />
        </FormDialog>
      )}
    </Page>
  );
}
