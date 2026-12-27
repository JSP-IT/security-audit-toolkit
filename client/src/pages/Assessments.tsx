import { Link, useNavigate, useSearchParams } from 'react-router';
import { call, useApi, withQuery } from '../api/client';
import type { AssessmentRow, Created, PagedOfAssessmentRow, Person, TemplateRow } from '../api/types';
import { Meter } from '../charts';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Badge, Due, Empty, FilterCheck, FilterSelect, FormDialog, Icon, Input, List, Loaded, NothingFound, Page, Pager, PersonName, SearchBox, Select, TextArea, useFilters, useOptions } from '../ui';

export const AssessmentStatuses = ['inProgress', 'inReview', 'completed'] as const;

export function AssessmentStatusBadge({ value }: { value: AssessmentRow['status'] }) {
  const { tk } = useText();
  return <Badge kind={value === 'completed' ? 'good' : value === 'inReview' ? 'info' : 'neutral'}>{tk('assessmentStatus', value)}</Badge>;
}

function NewAssessment({ onClose }: { onClose: () => void }) {
  const { t } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const templates = useApi<TemplateRow[]>(org.api('templates'));
  const people = useApi<Person[]>(org.api('people'));
  const earlier = useApi<PagedOfAssessmentRow>(org.api('assessments?pageSize=100'));
  return (
    <FormDialog
      title={t('assessment.new')}
      submit={t('common.create')}
      onClose={onClose}
      onSave={(v) =>
        call<Created>('POST', org.api('assessments'), {
          title: v.text('title'),
          scope: v.optional('scope'),
          templateId: v.text('templateId'),
          leadId: v.optional('leadId'),
          dueOn: v.optional('dueOn'),
          copyFromId: v.optional('copyFromId'),
        })
      }
      onDone={(created) => void navigate(org.page(`assessments/${(created as Created).id}`))}
    >
      <Input name="title" label={t('common.title')} maxLength={200} required wide />
      <Select name="templateId" label={t('assessment.template')} empty={t('common.choose')} required wide options={(templates.data ?? []).map((x) => ({ value: x.id, label: `${x.name} (${t('template.controls', { n: x.controls })})` }))} />
      <Select name="leadId" label={t('assessment.lead')} empty={t('common.nobody')} options={(people.data ?? []).map((p) => ({ value: p.id, label: p.name }))} />
      <Input name="dueOn" type="date" label={t('common.dueOn')} />
      <TextArea name="scope" label={t('assessment.scope')} hint={t('assessment.scopeHint')} maxLength={2000} />
      {(earlier.data?.items.length ?? 0) > 0 && (
        <Select name="copyFromId" label={t('assessment.copyFrom')} hint={t('assessment.copyFromHint')} empty={t('assessment.copyNothing')} wide options={(earlier.data?.items ?? []).map((a) => ({ value: a.id, label: a.title }))} />
      )}
    </FormDialog>
  );
}

export default function Assessments() {
  const { t, percent, date } = useText();
  const org = useOrg();
  const filters = useFilters();
  const options = useOptions();
  const [params, setParams] = useSearchParams();
  const names = ['search', 'status', 'overdue', 'sort', 'descending', 'page'];
  const query = useApi<PagedOfAssessmentRow>(withQuery(org.api('assessments'), Object.fromEntries(names.map((n) => [n, filters.get(n)]))), true);
  const open = params.get('new') === 'true' && org.can('audit');
  const setOpen = (value: boolean) => {
    setParams(value ? { new: 'true' } : {}, { replace: true });
  };
  const add = org.can('audit') && (
    <button type="button" className="button primary" onClick={() => { setOpen(true); }}>
      <Icon name="plus" /> {t('assessment.new')}
    </button>
  );
  return (
    <Page title={t('nav.assessments')} actions={add}>
      <div className="filters">
        <SearchBox filters={filters} label={t('assessment.search')} />
        <FilterSelect filters={filters} name="status" label={t('filter.anyStatus')} options={options('assessmentStatus', AssessmentStatuses)} />
        <FilterCheck filters={filters} name="overdue" label={t('filter.overdue')} />
        <Link to={org.page('schedules')} className="button">
          <Icon name="calendar" /> {t('nav.schedules')}
        </Link>
      </div>
      <Loaded query={query}>
        {(page) =>
          page.items.length > 0 ? (
            <>
              <List
                label={t('nav.assessments')}
                filters={filters}
                defaultSort={{ sort: 'createdAt', down: true }}
                rows={page.items}
                id={(a) => a.id}
                columns={[
                  {
                    label: t('common.title'),
                    sort: 'title',
                    render: (a) => (
                      <>
                        <Link to={org.page(`assessments/${a.id}`)}>{a.title}</Link>
                        <span className="small">{a.templateName}</span>
                      </>
                    ),
                  },
                  { label: t('common.status'), render: (a) => <AssessmentStatusBadge value={a.status} /> },
                  {
                    label: t('assessment.progress'),
                    render: (a) => (
                      <span className="progress">
                        <Meter value={a.assessed} max={a.controls} label={t('assessment.progress')} /> {a.assessed}/{a.controls}
                      </span>
                    ),
                  },
                  { label: t('common.score'), sort: 'score', down: true, align: 'right', render: (a) => percent(a.score) },
                  { label: t('assessment.lead'), render: (a) => <PersonName person={a.lead} /> },
                  { label: t('common.dueOn'), sort: 'dueOn', render: (a) => <Due date={a.dueOn} overdue={a.overdue} /> },
                  { label: t('common.createdAt'), sort: 'createdAt', down: true, render: (a) => date(a.createdAt) },
                ]}
              />
              <Pager page={page} filters={filters} />
            </>
          ) : filters.any && !open ? (
            <NothingFound filters={filters} />
          ) : (
            <Empty icon="assessment" title={t('assessment.none')} action={add}>
              {t('assessment.noneText')}
            </Empty>
          )
        }
      </Loaded>
      {open && <NewAssessment onClose={() => { setOpen(false); }} />}
    </Page>
  );
}
