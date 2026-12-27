import { useState } from 'react';
import { call, useApi } from '../api/client';
import type { ScheduleView, TemplateRow } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Badge, Checkbox, ConfirmDialog, Empty, FormDialog, Icon, Input, List, Loaded, Page, PersonName, Select } from '../ui';
import { PersonSelect } from './parts';
import { TemplateTabs } from './Templates';

export default function Schedules() {
  const { t, date } = useText();
  const org = useOrg();
  const query = useApi<ScheduleView[]>(org.api('schedules'));
  const templates = useApi<TemplateRow[]>(org.api('templates'));
  const [edit, setEdit] = useState<ScheduleView | 'new' | null>(null);
  const [remove, setRemove] = useState<ScheduleView | null>(null);
  const current = edit === 'new' || edit === null ? undefined : edit;
  const add = org.can('audit') && (
    <button type="button" className="button primary" onClick={() => { setEdit('new'); }}>
      <Icon name="plus" /> {t('schedule.new')}
    </button>
  );
  return (
    <Page title={t('nav.schedules')} intro={t('schedule.intro')} actions={add}>
      <TemplateTabs />
      <Loaded query={query}>
        {(rows) =>
          rows.length === 0 ? (
            <Empty icon="calendar" title={t('schedule.none')} action={add}>
              {t('schedule.noneText')}
            </Empty>
          ) : (
            <List
              label={t('nav.schedules')}
              rows={rows}
              id={(s) => s.id}
              columns={[
                {
                  label: t('common.title'),
                  render: (s) => (
                    <>
                      {s.title} {!s.enabled && <Badge>{t('schedule.paused')}</Badge>}
                      <span className="small">{s.templateName}</span>
                    </>
                  ),
                },
                { label: t('schedule.interval'), render: (s) => t('schedule.months', { n: s.intervalMonths }) },
                { label: t('schedule.next'), render: (s) => date(s.nextDueOn) },
                { label: t('assessment.lead'), render: (s) => <PersonName person={s.lead} /> },
                {
                  label: t('common.actions'),
                  render: (s) =>
                    org.can('audit') && (
                      <span className="buttons">
                        <button type="button" className="button small" aria-label={`${t('common.edit')}: ${s.title}`} onClick={() => { setEdit(s); }}>
                          {t('common.edit')}
                        </button>
                        <button type="button" className="button small" aria-label={`${t('common.delete')}: ${s.title}`} onClick={() => { setRemove(s); }}>
                          {t('common.delete')}
                        </button>
                      </span>
                    ),
                },
              ]}
            />
          )
        }
      </Loaded>
      {edit && templates.data && (
        <FormDialog
          title={t(current ? 'schedule.edit' : 'schedule.new')}
          submit={t('common.save')}
          done={t('common.saved')}
          onClose={() => { setEdit(null); }}
          onSave={(v) =>
            call(current ? 'PUT' : 'POST', org.api(current ? `schedules/${current.id}` : 'schedules'), {
              title: v.text('title'),
              templateId: v.text('templateId'),
              leadId: v.optional('leadId'),
              intervalMonths: v.number('intervalMonths'),
              nextDueOn: v.text('nextDueOn'),
              leadDays: v.number('leadDays'),
              enabled: v.checked('enabled'),
            })
          }
        >
          <Input name="title" label={t('common.title')} hint={t('schedule.titleHint')} defaultValue={current?.title} maxLength={160} required wide />
          <Select name="templateId" label={t('assessment.template')} defaultValue={current?.templateId} options={templates.data.map((x) => ({ value: x.id, label: x.name }))} required wide />
          <PersonSelect name="leadId" label={t('assessment.lead')} value={current?.lead?.id} />
          <Select name="intervalMonths" label={t('schedule.interval')} defaultValue={current?.intervalMonths ?? 12} options={[...new Set([1, 3, 6, 12, 24, 36, current?.intervalMonths ?? 12])].sort((a, b) => a - b).map((n) => ({ value: n, label: t('schedule.months', { n }) }))} required />
          <Input name="nextDueOn" type="date" label={t('schedule.next')} defaultValue={current?.nextDueOn} required />
          <Input name="leadDays" type="number" label={t('schedule.leadDays')} hint={t('schedule.leadDaysHint')} defaultValue={current?.leadDays ?? 30} min={0} max={90} required />
          <Checkbox name="enabled" label={t('schedule.enabled')} defaultChecked={current?.enabled ?? true} />
        </FormDialog>
      )}
      {remove && <ConfirmDialog title={t('schedule.delete')} text={t('schedule.deleteText', { title: remove.title })} submit={t('common.delete')} done={t('common.deleted')} onClose={() => { setRemove(null); }} onSave={() => call('DELETE', org.api(`schedules/${remove.id}`))} />}
    </Page>
  );
}
