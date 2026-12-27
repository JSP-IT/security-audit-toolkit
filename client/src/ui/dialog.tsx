import { useEffect, useId, useRef, type ReactNode } from 'react';
import type { ApiError } from '../api/client';
import { useChange } from '../api/client';
import { useText } from '../i18n';
import { Form, type Values } from './form';
import { Icon } from './icons';
import { useToast } from './toast';

/** The browser's own modal dialog: it keeps the focus inside, closes with Esc and gives the focus back. */
export function Dialog({ title, onClose, children, wide }: { title: string; onClose: () => void; children: ReactNode; wide?: boolean }) {
  const { t } = useText();
  const id = useId();
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    const element = dialog.current;
    element?.showModal();
    return () => {
      element?.close();
    };
  }, []);
  return (
    <dialog
      ref={dialog}
      className={wide ? 'dialog wide' : 'dialog'}
      aria-labelledby={id}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
    >
      <header>
        <h2 id={id}>{title}</h2>
        <button type="button" className="icon-button" onClick={onClose} aria-label={t('common.close')}>
          <Icon name="close" />
        </button>
      </header>
      {children}
    </dialog>
  );
}

interface FormDialogProps {
  title: string;
  submit: string;
  /** Saves the values. The dialog closes when it succeeds, and stays open with the error when not. */
  onSave: (values: Values) => Promise<unknown>;
  onClose: () => void;
  onDone?: (value: unknown) => void;
  done?: string;
  danger?: boolean;
  wide?: boolean;
  children: ReactNode;
}

export function FormDialog({ title, submit, onSave, onClose, onDone, done, danger, wide, children }: FormDialogProps) {
  const { t } = useText();
  const { run, busy, error } = useChange();
  const toast = useToast();
  return (
    <Dialog title={title} onClose={onClose} wide={wide}>
      <Form
        error={error}
        onSubmit={(values) => {
          void run(() => onSave(values)).then((result) => {
            if (!result) return;
            if (done) toast(done);
            onClose();
            onDone?.(result.value);
          });
        }}
      >
        {children}
        <footer className="buttons">
          <button type="button" className="button" onClick={onClose}>
            {t('common.cancel')}
          </button>
          <button type="submit" className={danger ? 'button danger' : 'button primary'} disabled={busy}>
            {submit}
          </button>
        </footer>
      </Form>
    </Dialog>
  );
}

export function ConfirmDialog(props: Omit<FormDialogProps, 'children' | 'danger'> & { text: ReactNode; children?: ReactNode; safe?: boolean }) {
  const { text, children, safe, ...rest } = props;
  return (
    <FormDialog {...rest} danger={!safe}>
      <p className="confirm-text">{text}</p>
      {children}
    </FormDialog>
  );
}

export type { ApiError };
