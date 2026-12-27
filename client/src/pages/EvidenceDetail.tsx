import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { call, download, useApi, useChange } from '../api/client';
import type { EvidenceView, Info } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Card, ConfirmDialog, FormDialog, Input, Loaded, Page, TextArea } from '../ui';
import { EvidenceState } from './Evidence';
import { PersonSelect, UploadFields, uploadForm } from './parts';

function Content({ data }: { data: EvidenceView }) {
  const { t, date, time, size, error: text } = useText();
  const org = useOrg();
  const navigate = useNavigate();
  const info = useApi<Info>('info');
  const { run, error } = useChange();
  const [dialog, setDialog] = useState<'edit' | 'version' | 'delete' | null>(null);
  const path = org.api(`evidence/${data.id}`);
  const close = () => {
    setDialog(null);
  };
  return (
    <Page
      title={data.title}
      back={{ to: org.page('evidence'), label: t('nav.evidence') }}
      intro={<EvidenceState state={data.state} expiresOn={data.expiresOn} />}
      actions={
        <>
          {org.can('contribute') && (
            <>
              <button type="button" className="button primary" onClick={() => { setDialog('version'); }}>
                {t('evidence.newVersion')}
              </button>
              <button type="button" className="button" onClick={() => { setDialog('edit'); }}>
                {t('common.edit')}
              </button>
            </>
          )}
          {org.can('audit') && (
            <button type="button" className="button danger-outline" onClick={() => { setDialog('delete'); }}>
              {t('common.delete')}
            </button>
          )}
        </>
      }
    >
      {error && <Alert>{text(error)}</Alert>}
      <div className="grid two-one">
        <Card title={t('evidence.versions')}>
          <ul className="rows">
            {data.versions.map((v) => (
              <li key={v.id}>
                <div>
                  <strong>
                    {v.number}. {v.fileName}
                  </strong>
                  <span className="small">
                    {size(v.size)} · {time(v.uploadedAt)} · {v.uploadedBy ?? '–'}
                    {v.encrypted && ` · ${t('evidence.encrypted')}`}
                  </span>
                  {v.note && <span className="small">{v.note}</span>}
                  <span className="small hash">SHA-256 {v.sha256}</span>
                </div>
                <span className="buttons">
                  <button type="button" className="button small" onClick={() => void run(() => download(`${path}/versions/${v.id}/file`))}>
                    {t('common.download')}
                  </button>
                  {v.redactable && (
                    <button type="button" className="button small" title={t('evidence.redactedHint')} onClick={() => void run(() => download(`${path}/versions/${v.id}/file?redacted=true`))}>
                      {t('evidence.redacted')}
                    </button>
                  )}
                </span>
              </li>
            ))}
          </ul>
        </Card>
        <Card title={t('common.details')}>
          <dl>
            <dt>{t('common.description')}</dt>
            <dd className="prewrap">{data.description || '–'}</dd>
            <dt>{t('common.owner')}</dt>
            <dd>{data.owner?.name ?? '–'}</dd>
            <dt>{t('evidence.collectedOn')}</dt>
            <dd>{date(data.collectedOn)}</dd>
            <dt>{t('evidence.expiresOn')}</dt>
            <dd>{date(data.expiresOn)}</dd>
          </dl>
          <h3>{t('evidence.usedIn')}</h3>
          {data.controls.length + data.risks.length === 0 ? (
            <p className="nothing">{t('evidence.unused')}</p>
          ) : (
            <ul className="plain-list">
              {data.controls.map((c) => (
                <li key={c.itemId}>
                  <Link to={org.page(`assessments/${c.assessmentId}?search=${encodeURIComponent(c.code)}`)}>
                    {c.code} {c.title}
                  </Link>
                  <span className="small">{c.assessmentTitle}</span>
                </li>
              ))}
              {data.risks.map((r) => (
                <li key={r.id}>
                  <Link to={org.page(`risks/${r.id}`)}>
                    R-{r.number} {r.title}
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
      {dialog === 'version' && info.data && (
        <FormDialog title={t('evidence.newVersion')} submit={t('common.upload')} done={t('evidence.added')} onClose={close} onSave={(v) => call('POST', `${path}/versions`, uploadForm(v))}>
          <UploadFields version maxBytes={info.data.maxUploadBytes} />
        </FormDialog>
      )}
      {dialog === 'edit' && (
        <FormDialog
          title={t('evidence.edit')}
          submit={t('common.save')}
          done={t('common.saved')}
          onClose={close}
          onSave={(v) =>
            call('PUT', path, { title: v.text('title'), description: v.optional('description'), ownerId: v.optional('ownerId'), collectedOn: v.text('collectedOn'), expiresOn: v.optional('expiresOn'), rowVersion: data.rowVersion })
          }
        >
          <Input name="title" label={t('common.title')} defaultValue={data.title} maxLength={200} required wide />
          <TextArea name="description" label={t('common.description')} defaultValue={data.description} maxLength={4000} />
          <PersonSelect name="ownerId" label={t('common.owner')} value={data.owner?.id} />
          <Input name="collectedOn" type="date" label={t('evidence.collectedOn')} defaultValue={data.collectedOn} required />
          <Input name="expiresOn" type="date" label={t('evidence.expiresOn')} defaultValue={data.expiresOn ?? ''} />
        </FormDialog>
      )}
      {dialog === 'delete' && (
        <ConfirmDialog
          title={t('evidence.delete')}
          text={t('evidence.deleteText', { title: data.title, n: data.versions.length })}
          submit={t('common.delete')}
          done={t('common.deleted')}
          onClose={close}
          onSave={() => call('DELETE', path)}
          onDone={() => void navigate(org.page('evidence'))}
        />
      )}
    </Page>
  );
}

export default function EvidenceDetail() {
  const { id } = useParams();
  const org = useOrg();
  const query = useApi<EvidenceView>(org.api(`evidence/${id ?? ''}`));
  return <Loaded query={query}>{(data) => <Content data={data} />}</Loaded>;
}
