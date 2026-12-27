import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { download, useApi, useChange, withQuery } from '../api/client';
import type { CategoryView, PagedOfAssessmentRow } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Card, Checkbox, Empty, Form, Icon, Loaded, Page, Select, useOptions, useToast, type IconName } from '../ui';

const Kinds: { key: string; icon: IconName; assessment: boolean; compare: 'no' | 'optional' | 'required' }[] = [
  { key: 'executive', icon: 'dashboard', assessment: true, compare: 'optional' },
  { key: 'technical', icon: 'assessment', assessment: true, compare: 'no' },
  { key: 'remediation', icon: 'action', assessment: false, compare: 'no' },
  { key: 'comparison', icon: 'report', assessment: true, compare: 'required' },
];

export default function Reports() {
  const { t, tk, date, language } = useText();
  const org = useOrg();
  const options = useOptions();
  const toast = useToast();
  const [params] = useSearchParams();
  const [kind, setKind] = useState('executive');
  const [some, setSome] = useState(false);
  const assessments = useApi<PagedOfAssessmentRow>(org.api('assessments?pageSize=200'));
  const categories = useApi<CategoryView[]>(org.api('categories'));
  const { run, busy, error } = useChange();
  const chosen = Kinds.find((k) => k.key === kind);
  if (!chosen) return null;
  return (
    <Page title={t('nav.reports')} intro={t('report.intro')}>
      <Loaded query={assessments}>
        {(page) => {
          const list = page.items.map((a) => ({ value: a.id, label: `${a.title} (${tk('assessmentStatus', a.status)}, ${date(a.completedAt ?? a.createdAt)})` }));
          const first = params.get('assessment') ?? page.items[0]?.id;
          const missing = (chosen.assessment && list.length === 0) || (chosen.compare === 'required' && list.length < 2);
          return (
            <Card>
              <Form
                error={error}
                onSubmit={(v) => {
                  const path = withQuery(org.api(`reports/${kind}`), {
                    format: v.text('format'),
                    language: v.text('language'),
                    assessmentId: v.optional('assessmentId'),
                    compareToId: v.optional('compareToId'),
                    categories: some ? v.all('categories').join(',') : null,
                  });
                  // These two are on by default, so "no" has to be said.
                  const redact = v.checked('redact') ? '' : '&redact=false';
                  const frameworks = kind === 'technical' && !v.checked('frameworks') ? '&frameworks=false' : '';
                  void run(() => download(path + redact + frameworks)).then((done) => {
                    if (done) toast(t('report.ready'));
                  });
                }}
              >
                <fieldset className="choices wide">
                  <legend>{t('report.kind')}</legend>
                  {Kinds.map((k) => (
                    <label key={k.key} className="choice">
                      <input type="radio" name="kind" value={k.key} checked={kind === k.key} onChange={() => { setKind(k.key); }} />
                      <span>
                        <strong>
                          <Icon name={k.icon} /> {tk('reportKind', k.key)}
                        </strong>
                        <span className="small">{tk('reportText', k.key)}</span>
                      </span>
                    </label>
                  ))}
                </fieldset>
                {missing ? (
                  <Empty icon="assessment" title={t('assessment.none')}>
                    {t(chosen.compare === 'required' ? 'report.needsTwo' : 'report.needsOne')}
                  </Empty>
                ) : (
                  <>
                    {chosen.assessment && <Select key={`a-${kind}`} name="assessmentId" label={t('report.assessment')} defaultValue={first} options={list} required wide />}
                    {chosen.compare !== 'no' && (
                      <Select
                        key={`c-${kind}`}
                        name="compareToId"
                        label={t('report.compareTo')}
                        empty={chosen.compare === 'optional' ? t('report.noCompare') : t('common.choose')}
                        defaultValue={chosen.compare === 'required' ? page.items.find((a) => a.id !== first)?.id : undefined}
                        options={list}
                        required={chosen.compare === 'required'}
                        wide
                      />
                    )}
                    <Select name="format" label={t('report.format')} options={options('format', ['pdf', 'csv', 'json'])} required />
                    <Select name="language" label={t('common.language')} defaultValue={language} options={options('language', ['fi', 'en'])} required />
                    <Checkbox name="redact" label={t('report.redact')} hint={t('report.redactHint')} defaultChecked />
                    {kind === 'technical' && <Checkbox name="frameworks" label={t('report.frameworks')} hint={t('report.frameworksHint')} defaultChecked />}
                    <Checkbox name="some" label={t('report.someCategories')} checked={some} onChange={(e) => { setSome(e.target.checked); }} />
                    {some && (
                      <fieldset className="wide checks">
                        <legend>{t('settings.categories')}</legend>
                        {(categories.data ?? []).map((c) => (
                          <Checkbox key={c.id} name="categories" value={c.key} label={c.name} defaultChecked />
                        ))}
                      </fieldset>
                    )}
                    <div className="wide">
                      <Alert kind="info">{t('report.notice')}</Alert>
                    </div>
                    <div className="buttons wide">
                      <button type="submit" className="button primary" disabled={busy}>
                        {t(busy ? 'report.making' : 'report.download')}
                      </button>
                    </div>
                  </>
                )}
              </Form>
            </Card>
          );
        }}
      </Loaded>
    </Page>
  );
}
