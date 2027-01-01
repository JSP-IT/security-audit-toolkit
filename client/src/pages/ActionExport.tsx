import { useState } from 'react';
import { download, useApi, useChange, withQuery, type Query } from '../api/client';
import type { ExportChoices } from '../api/types';
import { useText } from '../i18n';
import { useOrg } from '../session';
import { Alert, Dialog, Loaded, SeverityBadge, useToast } from '../ui';

/** Shows the actions as they would be in the file, and saves the chosen ones. Nothing is sent to another application. */
function ExportDialog({ query, onClose }: { query: Query; onClose: () => void }) {
  const { t, date, error: text } = useText();
  const org = useOrg();
  const toast = useToast();
  const choices = useApi<ExportChoices>(withQuery(org.api('actions/export'), query));
  const { run, busy, error } = useChange();
  const [chosen, setChosen] = useState<string[]>([]);
  const choose = (id: string, on: boolean) => { setChosen((ids) => (on ? [...ids, id] : ids.filter((i) => i !== id))); };
  const save = () => {
    void run(() => download(org.api('actions/export'), { ids: chosen })).then((done) => {
      if (!done) return;
      toast(t('actionExport.done'));
      onClose();
    });
  };
  return (
    <Dialog title={t('actionExport.title')} onClose={onClose} wide>
      <div className="dialog-body">
        <p>{t('actionExport.text')}</p>
        <p className="hint">{t('actionExport.content')}</p>
        <Loaded query={choices}>
          {({ actions, total }) =>
            actions.length === 0 ? (
              <p className="nothing">{t('actionExport.none')}</p>
            ) : (
              <>
                <div>
                  <button type="button" className="button small" onClick={() => { setChosen(chosen.length === actions.length ? [] : actions.map((a) => a.id)); }}>
                    {t(chosen.length === actions.length ? 'actionExport.chooseNone' : 'actionExport.chooseAll')}
                  </button>
                </div>
                {total > actions.length && <p className="hint">{t('actionExport.more', { n: actions.length, total })}</p>}
                <ul className="rows">
                  {actions.map((a) => (
                    <li key={a.id}>
                      <div className="field check">
                        <input type="checkbox" id={`export-${a.id}`} checked={chosen.includes(a.id)} onChange={(event) => { choose(a.id, event.target.checked); }} />
                        <label htmlFor={`export-${a.id}`}>{a.title}</label>
                      </div>
                      <SeverityBadge value={a.severity} />
                      <div className="exported">
                        <span className="small">
                          R-{a.risk.number} {a.risk.title} · {t('common.dueOn')}: {a.dueOn ? date(a.dueOn) : '–'}
                        </span>
                        {a.url && <span className="small">{a.url}</span>}
                        {a.instructions && <p className="prewrap">{a.instructions}</p>}
                      </div>
                    </li>
                  ))}
                </ul>
              </>
            )
          }
        </Loaded>
        {/* Beside the button, because the list can be long. */}
        {error && <Alert>{text(error)}</Alert>}
        <footer className="buttons">
          <button type="button" className="button" onClick={onClose}>
            {t('common.cancel')}
          </button>
          <button type="button" className="button primary" disabled={busy || chosen.length === 0} onClick={save}>
            {t('actionExport.save', { n: chosen.length })}
          </button>
        </footer>
      </div>
    </Dialog>
  );
}

/** @param query Which actions are offered: the filters of the list, or the risk. */
export function ExportButton({ query, small }: { query: Query; small?: boolean }) {
  const { t } = useText();
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" className={small ? 'button small' : 'button'} onClick={() => { setOpen(true); }}>
        {t('actionExport.open')}
      </button>
      {open && <ExportDialog query={query} onClose={() => { setOpen(false); }} />}
    </>
  );
}
