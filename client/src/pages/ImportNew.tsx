import { useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { call, useApi, useChange } from '../api/client';
import type { AdapterView, AssessmentView, Created, Info, PagedOfAssessmentRow, Preview } from '../api/types';
import { has, useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Card, Checkbox, Form, Input, List, Page, Select, SeverityBadge, useOptions, useToast } from '../ui';
import { Outcome } from './Imports';

/** The controls of an open assessment that the report becomes evidence for. */
function ControlChoice({ category }: { category: string }) {
  const { t } = useText();
  const org = useOrg();
  const [assessment, setAssessment] = useState('');
  const [all, setAll] = useState(false);
  const list = useApi<PagedOfAssessmentRow>(org.api('assessments?pageSize=100'));
  const detail = useApi<AssessmentView>(assessment ? org.api(`assessments/${assessment}`) : null);
  const open = (list.data?.items ?? []).filter((a) => a.status !== 'completed');
  if (open.length === 0) return null;
  const items = detail.data?.items.filter((i) => all || i.categoryKey === category) ?? [];
  return (
    <>
      <Select name="assessment" label={t('import.linkTo')} hint={t('import.linkHint')} empty={t('import.linkNothing')} value={assessment} onChange={(e) => { setAssessment(e.target.value); }} options={open.map((a) => ({ value: a.id, label: a.title }))} wide />
      {detail.data && (
        <fieldset className="wide checks">
          <legend>{t('assessment.controls')}</legend>
          {items.map((i) => (
            <Checkbox key={i.id} name="itemIds" value={i.id} label={`${i.code} ${i.title}`} />
          ))}
          {items.length === 0 && <p className="nothing">{t('common.nothingFound')}</p>}
          {!all && (
            <button type="button" className="link" onClick={() => { setAll(true); }}>
              {t('import.allControls')}
            </button>
          )}
        </fieldset>
      )}
    </>
  );
}

/** What a report does not tell, for those that could be taken for more than they are. */
export function Limits({ adapter }: { adapter: string }) {
  const { t } = useText();
  const key = `adapterNote.${adapter}`;
  return has(key) ? <Alert kind="info">{t(key)}</Alert> : null;
}

export function Facts({ facts }: { facts: Record<string, string> }) {
  const { tk } = useText();
  return (
    <dl className="facts">
      {Object.entries(facts).map(([key, value]) => (
        <div key={key}>
          <dt>{tk('fact', key)}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}

function NewImport() {
  const { t, tk, time, size } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const options = useOptions();
  const toast = useToast();
  const info = useApi<Info>('info');
  const adapters = useApi<AdapterView[]>(org.api('imports/adapters'));
  const { run, busy, error } = useChange();
  const [chosen, setChosen] = useState<{ file: File; adapter: string | null; preview: Preview } | null>(null);
  const form = (file: File, adapter: string | null) => {
    const data = new FormData();
    data.append('file', file);
    if (adapter) data.append('adapter', adapter);
    return data;
  };
  const preview = chosen?.preview;
  return (
    <Page title={t('import.new')} back={{ to: org.page('imports'), label: t('nav.imports') }}>
      <ol className="steps">
        <li aria-current={chosen ? undefined : 'step'}>{t('import.step1')}</li>
        <li aria-current={chosen ? 'step' : undefined}>{t('import.step2')}</li>
      </ol>
      {!chosen || !preview ? (
        <Card title={t('import.step1')}>
          <Form
            error={error}
            onSubmit={(v) => {
              const file = v.data.get('file');
              if (!(file instanceof File)) return;
              const adapter = v.optional('adapter');
              void run(() => call<Preview>('POST', org.api('imports/preview'), form(file, adapter))).then((result) => {
                if (result) setChosen({ file, adapter, preview: result.value });
              });
            }}
          >
            <Input name="file" type="file" accept=".json,.csv" label={t('evidence.file')} hint={info.data && t('evidence.fileHint', { size: size(info.data.maxUploadBytes) })} required wide />
            <Select name="adapter" label={t('import.adapter')} empty={t('import.recognise')} options={options('adapter', (adapters.data ?? []).map((a) => a.key))} wide />
            <div className="buttons wide">
              <button type="submit" className="button primary" disabled={busy}>
                {t('import.preview')}
              </button>
            </div>
          </Form>
          <h3>{t('import.formats')}</h3>
          <ul className="plain-list">
            {(adapters.data ?? []).map((a) => (
              <li key={a.key}>
                <strong>{tk('adapter', a.key)}</strong> <span className="small">{tk('adapterText', a.key)}</span>
              </li>
            ))}
          </ul>
          <p className="hint">{t('import.readOnly')}</p>
        </Card>
      ) : (
        <Card title={preview.title || chosen.file.name}>
          <p>
            <Outcome value={preview.outcome} /> {tk('adapter', preview.adapter)}{' '}
            <span className="small">
              {preview.formatVersion === 'unversioned' ? t('import.unversioned') : t('import.version', { version: preview.formatVersion })}
              {preview.toolVersion && ` · ${t('import.toolVersion', { version: preview.toolVersion })}`}
            </span>
          </p>
          {preview.importedBefore && <Alert kind="info">{t('import.before', { time: time(preview.importedBefore) })}</Alert>}
          <Limits adapter={preview.adapter} />
          <Facts facts={preview.facts} />
          <h3>{t('import.findingsCount', { n: preview.findings.length })}</h3>
          {preview.findings.length > 0 && (
            <List
              label={t('import.findings')}
              rows={preview.findings.map((f, i) => ({ ...f, key: String(i) }))}
              id={(f) => f.key}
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
              ]}
            />
          )}
          <p className="hint">{t('import.explain')}</p>
          <Form
            error={error}
            onSubmit={(v) => {
              const data = form(chosen.file, chosen.adapter);
              const expires = v.optional('expiresOn');
              if (expires) data.append('expiresOn', expires);
              for (const item of v.all('itemIds')) data.append('itemIds', item);
              if (preview.importedBefore) data.append('again', 'true');
              void run(() => call<Created>('POST', org.api('imports'), data)).then((result) => {
                if (!result) return;
                toast(t('import.done'));
                void navigate(org.page(`imports/${result.value.id}`));
              });
            }}
          >
            <Input name="expiresOn" type="date" label={t('evidence.expiresOn')} hint={t('evidence.expiresHint')} />
            <ControlChoice category={preview.categoryKey} />
            <div className="buttons wide">
              <button type="submit" className="button primary" disabled={busy}>
                {t(preview.importedBefore ? 'import.again' : 'import.save')}
              </button>
              <button type="button" className="button" onClick={() => { setChosen(null); }}>
                {t('import.other')}
              </button>
              <Link className="button" to={org.page('imports')}>
                {t('common.cancel')}
              </Link>
            </div>
          </Form>
        </Card>
      )}
    </Page>
  );
}

/** The server refuses the import of a reader: the form is not shown to them even with the address of the page. */
export default function ImportNew() {
  const { t } = useText();
  return useOrg().can('contribute') ? <NewImport /> : <Alert>{t('error.forbidden')}</Alert>;
}
