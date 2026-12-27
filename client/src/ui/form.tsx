import { createContext, use, useEffect, useId, useRef, type ReactNode, type SubmitEvent } from 'react';
import type { ApiError } from '../api/client';
import { useText } from '../i18n';

const ErrorContext = createContext<ApiError | null>(null);

/** The values of a form by the names of its fields. An empty field is null. */
export class Values {
  constructor(readonly data: FormData) {}
  text(name: string): string {
    const value = this.data.get(name);
    return typeof value === 'string' ? value.trim() : '';
  }
  optional(name: string): string | null {
    return this.text(name) || null;
  }
  number(name: string): number {
    return Number(this.text(name));
  }
  optionalNumber(name: string): number | null {
    return this.text(name) ? this.number(name) : null;
  }
  checked(name: string): boolean {
    return this.data.get(name) === 'on';
  }
  all(name: string): string[] {
    return this.data.getAll(name).filter((value) => typeof value === 'string');
  }
}

export function Form({ onSubmit, error, children, className = 'form' }: { onSubmit: (values: Values) => void; error?: ApiError | null; children: ReactNode; className?: string }) {
  const { error: text } = useText();
  const form = useRef<HTMLFormElement>(null);
  useEffect(() => {
    // The first field that the server refused gets the focus, so that also a screen reader finds it.
    if (error) form.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
  }, [error]);
  return (
    <ErrorContext value={error ?? null}>
      <form
        ref={form}
        className={className}
        onSubmit={(event: SubmitEvent<HTMLFormElement>) => {
          event.preventDefault();
          event.stopPropagation();
          onSubmit(new Values(new FormData(event.currentTarget)));
        }}
      >
        {error && <Alert>{text(error)}</Alert>}
        {children}
      </form>
    </ErrorContext>
  );
}

export function Alert({ children, kind = 'error' }: { children: ReactNode; kind?: 'error' | 'info' | 'success' }) {
  return (
    <div className={`alert ${kind}`} role={kind === 'error' ? 'alert' : 'status'}>
      {children}
    </div>
  );
}

function useField(name: string, hint?: ReactNode) {
  const id = useId();
  const { field } = useText();
  const message = use(ErrorContext)?.fields[name];
  const description = [message && `${id}-error`, hint && `${id}-hint`].filter(Boolean).join(' ') || undefined;
  return { id, message: message && field(message), props: { id, name, 'aria-invalid': message ? true : undefined, 'aria-describedby': description } };
}

function Frame({ id, label, hint, message, required, children, wide }: { id: string; label: ReactNode; hint?: ReactNode; message?: string; required?: boolean; children: ReactNode; wide?: boolean }) {
  const { t } = useText();
  return (
    <div className={wide ? 'field wide' : 'field'}>
      <label htmlFor={id}>
        {label}
        {required === false && <span className="optional"> {t('form.optional')}</span>}
      </label>
      {children}
      {message && (
        <p className="field-error" id={`${id}-error`}>
          {message}
        </p>
      )}
      {hint && (
        <p className="hint" id={`${id}-hint`}>
          {hint}
        </p>
      )}
    </div>
  );
}

interface FieldProps {
  name: string;
  label: ReactNode;
  hint?: ReactNode;
  required?: boolean;
  wide?: boolean;
}

export function Input({ name, label, hint, required = false, wide, ...rest }: FieldProps & Omit<React.ComponentProps<'input'>, 'name'>) {
  const { id, message, props } = useField(name, hint);
  return (
    <Frame id={id} label={label} hint={hint} message={message} required={required} wide={wide}>
      <input {...props} required={required} {...rest} />
    </Frame>
  );
}

export function TextArea({ name, label, hint, required = false, wide = true, ...rest }: FieldProps & Omit<React.ComponentProps<'textarea'>, 'name'>) {
  const { id, message, props } = useField(name, hint);
  return (
    <Frame id={id} label={label} hint={hint} message={message} required={required} wide={wide}>
      <textarea rows={3} {...props} required={required} {...rest} />
    </Frame>
  );
}

export interface Option {
  value: string | number;
  label: string;
}

export function Select({ name, label, hint, required = false, wide, options, empty, ...rest }: FieldProps & { options: Option[]; empty?: string } & Omit<React.ComponentProps<'select'>, 'name'>) {
  const { id, message, props } = useField(name, hint);
  return (
    <Frame id={id} label={label} hint={hint} message={message} required={required || empty !== undefined ? undefined : false} wide={wide}>
      <select {...props} required={required} {...rest}>
        {empty !== undefined && <option value="">{empty}</option>}
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </select>
    </Frame>
  );
}

export function Checkbox({ name, label, hint, ...rest }: { name: string; label: ReactNode; hint?: ReactNode } & Omit<React.ComponentProps<'input'>, 'name'>) {
  const { id, props } = useField(name, hint);
  return (
    <div className="field check wide">
      <input type="checkbox" {...props} {...rest} />
      <label htmlFor={id}>{label}</label>
      {hint && (
        <p className="hint" id={`${id}-hint`}>
          {hint}
        </p>
      )}
    </div>
  );
}
