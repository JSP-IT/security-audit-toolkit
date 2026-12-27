import { useState } from 'react';
import { call, useApi, useChange, withQuery } from '../api/client';
import type { CategoryView, Created, OrganizationView, OrgSettings, PagedOfEvidenceRow, Person, Severity } from '../api/types';
import { useText } from '../i18n';
import { useMe, useOrg } from '../session';
import { Alert, Dialog, FormDialog, Input, Select, SeverityBadge, TextArea, type Values } from '../ui';

export const Severities = ['critical', 'high', 'medium', 'low'] as const;

export function useSettings(): OrgSettings {
  const org = useOrg();
  return useApi<OrganizationView>(org.api()).data?.settings ?? {};
}

export function severityOf(score: number, settings: OrgSettings): Severity {
  if (score >= (settings.criticalFrom ?? 17)) return 'critical';
  if (score >= (settings.highFrom ?? 10)) return 'high';
  return score >= (settings.mediumFrom ?? 5) ? 'medium' : 'low';
}

/** The names of the five steps: those of the organisation, or the common ones. */
export function useSteps(): { likelihood: string[]; impact: string[] } {
  const { tk } = useText();
  const settings = useSettings();
  const names = (own: string[] | undefined, prefix: string) => [1, 2, 3, 4, 5].map((n) => own?.[n - 1] || tk(prefix, String(n)));
  return { likelihood: names(settings.likelihoodNames, 'likelihood'), impact: names(settings.impactNames, 'impact') };
}

export function PersonSelect({ name, label, value }: { name: string; label: string; value?: string | null }) {
  const { t } = useText();
  const org = useOrg();
  const people = useApi<Person[]>(org.api('people'));
  if (!people.data) return null;
  return <Select name={name} label={label} empty={t('common.nobody')} defaultValue={value ?? ''} options={people.data.map((p) => ({ value: p.id, label: p.name }))} />;
}

export interface RiskStart {
  title?: string;
  description?: string;
  categoryId?: string | null;
  likelihood?: number;
  impact?: number;
  ownerId?: string | null;
  dueOn?: string | null;
  remediation?: string;
}

/** The fields of a risk, with the resulting class shown while the numbers are chosen. */
export function RiskFields({ start = {}, category = true }: { start?: RiskStart; category?: boolean }) {
  const { t } = useText();
  const org = useOrg();
  const settings = useSettings();
  const steps = useSteps();
  const categories = useApi<CategoryView[]>(org.api('categories'));
  const [likelihood, setLikelihood] = useState(start.likelihood ?? 3);
  const [impact, setImpact] = useState(start.impact ?? 3);
  const options = (names: string[]) => names.map((name, i) => ({ value: i + 1, label: `${i + 1} – ${name}` }));
  if (!categories.data) return null;
  return (
    <>
      <Input name="title" label={t('common.title')} defaultValue={start.title} maxLength={200} required wide />
      <TextArea name="description" label={t('common.description')} defaultValue={start.description} maxLength={8000} />
      <Select name="likelihood" label={t('risk.likelihood')} value={likelihood} onChange={(e) => { setLikelihood(Number(e.target.value)); }} options={options(steps.likelihood)} required />
      <Select name="impact" label={t('risk.impact')} value={impact} onChange={(e) => { setImpact(Number(e.target.value)); }} options={options(steps.impact)} required />
      <p className="wide risk-class" aria-live="polite">
        {t('risk.class', { score: likelihood * impact })} <SeverityBadge value={severityOf(likelihood * impact, settings)} />
      </p>
      {category && <Select name="categoryId" label={t('common.category')} empty={t('common.none')} defaultValue={start.categoryId ?? ''} options={categories.data.map((c) => ({ value: c.id, label: c.name }))} />}
      <PersonSelect name="ownerId" label={t('common.owner')} value={start.ownerId} />
      <Input name="dueOn" type="date" label={t('common.dueOn')} defaultValue={start.dueOn ?? ''} />
      <TextArea name="remediation" label={t('risk.remediation')} hint={t('risk.remediationHint')} defaultValue={start.remediation} maxLength={8000} />
    </>
  );
}

export function riskValues(v: Values) {
  return {
    title: v.text('title'),
    description: v.optional('description'),
    categoryId: v.optional('categoryId'),
    likelihood: v.number('likelihood'),
    impact: v.number('impact'),
    ownerId: v.optional('ownerId'),
    dueOn: v.optional('dueOn'),
    remediation: v.optional('remediation'),
  };
}

export function NewRiskDialog({ start, itemId, onClose, onDone }: { start?: RiskStart; itemId?: string; onClose: () => void; onDone?: (id: string) => void }) {
  const { t } = useText();
  const org = useOrg();
  const me = useMe();
  return (
    <FormDialog
      wide
      title={t('risk.new')}
      submit={t('common.create')}
      done={t('risk.created')}
      onClose={onClose}
      onSave={(v) => call<Created>('POST', org.api('risks'), { ...riskValues(v), itemId: itemId ?? null })}
      onDone={(created) => onDone?.((created as Created).id)}
    >
      <RiskFields start={{ ownerId: me.id, ...start }} />
    </FormDialog>
  );
}

/** The fields of an uploaded document. */
export function UploadFields({ maxBytes, version = false }: { maxBytes: number; version?: boolean }) {
  const { t, size } = useText();
  const me = useMe();
  const [today] = useState(() => new Date().toLocaleDateString('sv'));
  return (
    <>
      <Input name="file" type="file" label={t('evidence.file')} hint={t('evidence.fileHint', { size: size(maxBytes) })} required wide />
      {version ? (
        <Input name="note" label={t('evidence.versionNote')} maxLength={1000} wide />
      ) : (
        <>
          <Input name="title" label={t('common.title')} hint={t('evidence.titleHint')} maxLength={200} wide />
          <TextArea name="description" label={t('common.description')} maxLength={4000} />
          <PersonSelect name="ownerId" label={t('common.owner')} value={me.id} />
        </>
      )}
      <Input name="collectedOn" type="date" label={t('evidence.collectedOn')} defaultValue={today} max={today} />
      <Input name="expiresOn" type="date" label={t('evidence.expiresOn')} hint={t('evidence.expiresHint')} />
    </>
  );
}

/** Empty fields are left out: the server then uses its own defaults. */
export function uploadForm(v: Values, extra: Record<string, string | undefined> = {}): FormData {
  const form = new FormData();
  for (const [key, value] of v.data) {
    if (value !== '') form.append(key, value);
  }
  for (const [key, value] of Object.entries(extra)) {
    if (value) form.append(key, value);
  }
  return form;
}

/** Chooses from the evidence that is already saved. */
export function EvidencePicker({ onPick, onClose, not }: { onPick: (id: string) => Promise<unknown>; onClose: () => void; not: string[] }) {
  const { t, date } = useText();
  const org = useOrg();
  const [search, setSearch] = useState('');
  const { error: text } = useText();
  const { run, busy, error } = useChange();
  const query = useApi<PagedOfEvidenceRow>(withQuery(org.api('evidence'), { search, sort: 'title', pageSize: 20 }), true);
  const rows = query.data?.items.filter((e) => !not.includes(e.id)) ?? [];
  return (
    <Dialog title={t('evidence.link')} onClose={onClose}>
      <div className="dialog-body">
        {error && <Alert>{text(error)}</Alert>}
        <input type="search" className="full" aria-label={t('evidence.search')} placeholder={t('evidence.search')} value={search} onChange={(e) => { setSearch(e.target.value); }} />
        {query.data && rows.length === 0 && <p className="nothing">{t('common.nothingFound')}</p>}
        <ul className="rows">
          {rows.map((e) => (
            <li key={e.id}>
              <div>
                {e.title}
                <span className="small">
                  {e.fileName} · {date(e.collectedOn)}
                </span>
              </div>
              <button
                type="button"
                className="button small"
                disabled={busy}
                aria-label={t('evidence.linkThis', { title: e.title })}
                onClick={() => {
                  void run(() => onPick(e.id)).then((done) => {
                    if (done) onClose();
                  });
                }}
              >
                {t('evidence.linkButton')}
              </button>
            </li>
          ))}
        </ul>
      </div>
    </Dialog>
  );
}
