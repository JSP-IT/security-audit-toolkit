import { createContext, use, useCallback, useRef, useState, type ReactNode } from 'react';
import { Icon } from './icons';

const ToastContext = createContext<(text: string) => void>(() => undefined);

export function useToast(): (text: string) => void {
  return use(ToastContext);
}

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<{ id: number; text: string }[]>([]);
  const next = useRef(0);
  const add = useCallback((text: string) => {
    next.current += 1;
    const id = next.current;
    setToasts((old) => [...old, { id, text }]);
    setTimeout(() => {
      setToasts((old) => old.filter((toast) => toast.id !== id));
    }, 5000);
  }, []);
  return (
    <ToastContext value={add}>
      {children}
      <div className="toasts" role="status" aria-live="polite">
        {toasts.map((toast) => (
          <div key={toast.id} className="toast">
            <Icon name="check" /> {toast.text}
          </div>
        ))}
      </div>
    </ToastContext>
  );
}
