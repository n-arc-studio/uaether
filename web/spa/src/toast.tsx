import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react';

// G2: トースト通知（自動消去＋履歴パネル）。操作結果を右上通知し、履歴はパネルで参照できる。

export type ToastKind = 'success' | 'error' | 'info';

export interface Toast {
  id: number;
  kind: ToastKind;
  message: string;
  at: number;
  dismissed: boolean;
}

interface ToastApi {
  push: (kind: ToastKind, message: string) => void;
  active: Toast[];
  history: Toast[];
  dismiss: (id: number) => void;
  showHistory: boolean;
  setShowHistory: (v: boolean) => void;
}

const ToastContext = createContext<ToastApi | null>(null);
const AUTO_DISMISS_MS = 5000;
const HISTORY_LIMIT = 50;
let nextToastId = 1;

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const [showHistory, setShowHistory] = useState(false);

  const dismiss = useCallback((id: number) => {
    setToasts((prev) => prev.map((t) => (t.id === id ? { ...t, dismissed: true } : t)));
  }, []);

  const push = useCallback((kind: ToastKind, message: string) => {
    const toast: Toast = { id: nextToastId++, kind, message, at: Date.now(), dismissed: false };
    setToasts((prev) => [...prev.slice(-(HISTORY_LIMIT - 1)), toast]);
    window.setTimeout(() => dismiss(toast.id), AUTO_DISMISS_MS);
  }, [dismiss]);

  const api = useMemo<ToastApi>(() => ({
    push,
    active: toasts.filter((t) => !t.dismissed),
    history: toasts,
    dismiss,
    showHistory,
    setShowHistory,
  }), [push, toasts, dismiss, showHistory]);

  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="toast-region" role="status" aria-live="polite">
        {api.active.map((t) => (
          <div key={t.id} className={`toast toast-${t.kind}`}>
            <span>{t.message}</span>
            <button className="toast-close" onClick={() => dismiss(t.id)} aria-label="閉じる">×</button>
          </div>
        ))}
        <button className="toast-toggle" onClick={() => setShowHistory(!showHistory)}>
          通知履歴 ({api.history.length})
        </button>
        {showHistory && (
          <div className="toast-history">
            {api.history.length === 0 && <p className="muted">通知はまだありません。</p>}
            {[...api.history].reverse().map((t) => (
              <div key={t.id} className={`toast-history-row toast-${t.kind}`}>
                <time>{new Date(t.at).toLocaleTimeString('ja-JP')}</time>
                <span>{t.message}</span>
              </div>
            ))}
          </div>
        )}
      </div>
    </ToastContext.Provider>
  );
}

/** トースト API（→ G2）。 */
export function useToast(): ToastApi {
  const ctx = useContext(ToastContext);
  if (!ctx) { throw new Error('ToastProvider の内側で使用する必要があります。'); }
  return ctx;
}
