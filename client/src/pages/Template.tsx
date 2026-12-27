import { useState } from 'react';
import { useNavigate, useParams } from 'react-router';
import { call, download, useApi, useChange } from '../api/client';
import type { CategoryView, ControlRequest, Created, TemplateView } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Badge, Card, Checkbox, ConfirmDialog, Dialog, Form, Icon, Input, Loaded, Page, Select, TextArea, useToast, type Values } from '../ui';

type Row = ControlRequest & { key: string };

/** Each mapping is written on its own row as "framework: reference". */
function mappingsText(control?: ControlRequest): string {
  return (control?.frameworks ?? []).map((f) => `${f.framework}: ${f.reference}`).join('\n');
}

export function readMappings(text: string): { framework: string; reference: string }[] {
  return text
    .split('\n')
    .map((line) => line.trim())
    .filter(Boolean)
    .map((line) => {
      // The name of a framework can have a colon in it (ISO/IEC 27001:2022), so the last one divides.
      const at = line.lastIndexOf(': ');
      return at < 0 ? { framework: line, reference: '' } : { framework: line.slice(0, at).trim(), reference: line.slice(at + 2).trim() };
    });
}

function ControlDialog({ control, categories, onSave, onClose }: { control?: Row; categories: CategoryView[]; onSave: (row: Omit<Row, 'key'>) => void; onClose: () => void }) {
  const { t } = useText();
  const read = (v: Values) => ({
    code: v.text('code'),
    title: v.text('title'),
    categoryId: v.text('categoryId'),
    guidance: v.optional('guidance'),
    weight: v.number('weight'),
    evidenceRequired: v.checked('evidenceRequired'),
    frameworks: readMappings(v.text('frameworks')),
  });
  return (
    <Dialog wide title={t(control ? 'template.editControl' : 'template.newControl')} onClose={onClose}>
      <Form
        onSubmit={(v) => {
          onSave(read(v));
          onClose();
        }}
      >
        <Input name="code" label={t('template.code')} defaultValue={control?.code} maxLength={30} required />
        <Select name="categoryId" label={t('common.category')} defaultValue={control?.categoryId ?? categories[0]?.id} options={categories.map((c) => ({ value: c.id, label: c.name }))} required />
        <Input name="title" label={t('template.controlTitle')} defaultValue={control?.title} maxLength={300} required wide />
        <TextArea name="guidance" label={t('template.guidance')} defaultValue={control?.guidance ?? ''} maxLength={4000} />
        <Input name="weight" type="number" label={t('template.weight')} hint={t('template.weightHint')} defaultValue={control?.weight ?? 1} min={1} max={5} required />
        <Checkbox name="evidenceRequired" label={t('template.evidenceRequired')} defaultChecked={control?.evidenceRequired} />
        <TextArea name="frameworks" label={t('template.frameworks')} hint={t('template.frameworksHint')} defaultValue={mappingsText(control)} />
        <footer className="buttons">
          <button type="button" className="button" onClick={onClose}>
            {t('common.cancel')}
          </button>
          <button type="submit" className="button primary">
            {t('template.keepControl')}
          </button>
        </footer>
      </Form>
    </Dialog>
  );
}

function Editor({ template, categories }: { template?: TemplateView; categories: CategoryView[] }) {
  const { t, error: text } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const toast = useToast();
  const { run, busy, error } = useChange();
  const [rows, setRows] = useState<Row[]>(() => (template?.controls ?? []).map((c) => ({ ...c, key: c.id })));
  const [edit, setEdit] = useState<Row | 'new' | null>(null);
  const [changed, setChanged] = useState(false);
  const [remove, setRemove] = useState(false);
  const mayEdit = org.can('audit');
  const change = (next: Row[]) => {
    setRows(next);
    setChanged(true);
  };
  const move = (index: number, by: number) => {
    const next = [...rows];
    const [row] = next.splice(index, 1);
    if (row) next.splice(index + by, 0, row);
    change(next);
  };
  const names = new Map(categories.map((c) => [c.id, c.name]));
  return (
    <Page
      title={template?.name ?? t('template.new')}
      back={{ to: org.page('templates'), label: t('nav.templates') }}
      intro={template && t('template.versionText', { version: template.version })}
      actions={
        template && (
          <>
            <button type="button" className="button" onClick={() => void run(() => download(org.api(`templates/${template.id}/file`))).then(() => undefined)}>
              {t('template.export')}
            </button>
            {mayEdit && (
              <button type="button" className="button danger-outline" onClick={() => { setRemove(true); }}>
                {t('common.delete')}
              </button>
            )}
          </>
        )
      }
    >
      {!mayEdit && error && <Alert>{text(error)}</Alert>}
      <Card title={t('common.details')}>
        <Form
          error={error}
          onSubmit={(v) => {
            const body = {
              name: v.text('name'),
              description: v.optional('description'),
              archived: v.checked('archived'),
              rowVersion: template?.rowVersion ?? 0,
              controls: rows.map(({ categoryId, code, title, guidance, weight, evidenceRequired, frameworks }) => ({ categoryId, code, title, guidance, weight, evidenceRequired, frameworks })),
            };
            void run(() => (template ? call('PUT', org.api(`templates/${template.id}`), body) : call<Created>('POST', org.api('templates'), body))).then((done) => {
              if (!done) return;
              toast(t('common.saved'));
              setChanged(false);
              void navigate(org.page(template ? 'templates' : `templates/${(done.value as Created).id}`));
            });
          }}
        >
          <fieldset disabled={!mayEdit} className="bare wide">
            <Input name="name" label={t('common.name')} defaultValue={template?.name} maxLength={160} required wide />
            <TextArea name="description" label={t('common.description')} defaultValue={template?.description} maxLength={1000} />
            {template && <Checkbox name="archived" label={t('template.archive')} hint={t('template.archiveHint')} defaultChecked={template.archived} />}
          </fieldset>
          <div className="wide">
            <header className="card-header">
              <h2>{t('template.controls', { n: rows.length })}</h2>
              {mayEdit && (
                <button type="button" className="button small" onClick={() => { setEdit('new'); }}>
                  <Icon name="plus" /> {t('template.newControl')}
                </button>
              )}
            </header>
            <p className="hint">{t('template.changeHint')}</p>
            <ol className="rows controls-edit">
              {rows.map((r, i) => (
                <li key={r.key}>
                  <div>
                    <strong>{r.code}</strong> {r.title}
                    <span className="small">
                      {names.get(r.categoryId)} · {t('template.weight')} {r.weight} {r.evidenceRequired && <Badge>{t('template.evidenceRequired')}</Badge>}
                    </span>
                  </div>
                  {mayEdit && (
                    <span className="buttons">
                      <button type="button" className="icon-button" disabled={i === 0} aria-label={t('template.moveUp', { title: r.code })} onClick={() => { move(i, -1); }}>
                        <Icon name="up" />
                      </button>
                      <button type="button" className="icon-button" disabled={i === rows.length - 1} aria-label={t('template.moveDown', { title: r.code })} onClick={() => { move(i, 1); }}>
                        <Icon name="down" />
                      </button>
                      <button type="button" className="button small" aria-label={`${t('common.edit')}: ${r.code}`} onClick={() => { setEdit(r); }}>
                        {t('common.edit')}
                      </button>
                      <button type="button" className="button small" aria-label={`${t('common.remove')}: ${r.code}`} onClick={() => { change(rows.filter((x) => x.key !== r.key)); }}>
                        {t('common.remove')}
                      </button>
                    </span>
                  )}
                </li>
              ))}
            </ol>
            {rows.length === 0 && <p className="nothing">{t('template.noControls')}</p>}
          </div>
          {mayEdit && (
            <div className="buttons wide sticky">
              <button type="submit" className="button primary" disabled={busy || rows.length === 0}>
                {t('common.save')}
              </button>
              {changed && <span className="small">{t('template.unsaved')}</span>}
            </div>
          )}
        </Form>
      </Card>
      {edit && (
        <ControlDialog
          control={edit === 'new' ? undefined : edit}
          categories={categories}
          onClose={() => { setEdit(null); }}
          onSave={(row) => { change(edit === 'new' ? [...rows, { ...row, key: crypto.getRandomValues(new Uint32Array(2)).join('-') }] : rows.map((r) => (r.key === edit.key ? { ...row, key: r.key } : r))); }}
        />
      )}
      {remove && template && (
        <ConfirmDialog title={t('template.delete')} text={t('template.deleteText', { title: template.name })} submit={t('common.delete')} done={t('common.deleted')} onClose={() => { setRemove(false); }} onSave={() => call('DELETE', org.api(`templates/${template.id}`))} onDone={() => void navigate(org.page('templates'))} />
      )}
    </Page>
  );
}

export default function Template() {
  const { id } = useParams();
  const org = useOrg();
  const template = useApi<TemplateView>(id === 'new' ? null : org.api(`templates/${id ?? ''}`));
  const categories = useApi<CategoryView[]>(org.api('categories'));
  return (
    <Loaded query={categories}>
      {(list) => (id === 'new' ? <Editor categories={list} /> : <Loaded query={template}>{(data) => <Editor key={data.rowVersion} template={data} categories={list} />}</Loaded>)}
    </Loaded>
  );
}
