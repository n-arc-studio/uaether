import type { ReactNode } from 'react';

// G3: 空 / ローディング / エラー状態の共通 UI。

/** スケルトン行（読み込み中の一覧プレースホルダ）。 */
export function SkeletonRows({ rows = 5, cols = 3 }: { rows?: number; cols?: number }) {
  return (
    <div aria-busy="true">
      {Array.from({ length: rows }, (_, r) => (
        <div className="skeleton-row" key={r}>
          {Array.from({ length: cols }, (_, c) => <div className="skeleton" key={c} />)}
        </div>
      ))}
    </div>
  );
}

/** 空状態（ガイド文＋次アクション）。 */
export function EmptyState({ title, hint, action }: { title: string; hint?: string; action?: ReactNode }) {
  return (
    <div className="empty-state">
      <p className="empty-title">{title}</p>
      {hint && <p className="muted">{hint}</p>}
      {action}
    </div>
  );
}

/** エラー状態（再試行ボタン付き、→ G3）。 */
export function ErrorState({ error, onRetry }: { error: Error; onRetry: () => void }) {
  return (
    <div className="error-state">
      <p className="empty-title">読み込みに失敗しました</p>
      <p className="muted">{error.message}</p>
      <button onClick={onRetry}>再試行</button>
    </div>
  );
}

/** 品質バッジ（色だけに依存しない、→ G8）。 */
export function SeverityBadge({ severity }: { severity: string }) {
  const label = severity === 'good' ? '良' : severity === 'uncertain' ? '不確実' : '異常';
  return <span className={`badge badge-${severity}`}>{label}</span>;
}
