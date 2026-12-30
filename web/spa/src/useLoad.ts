import { useCallback, useEffect, useRef, useState } from 'react';

export interface LoadState<T> {
  data: T | undefined;
  loading: boolean;
  error: Error | undefined;
  /** 再試行（→ G3 エラーバウンダリ）。 */
  reload: () => void;
}

/** fetch + ローディング / エラー状態のフック（→ G3）。 */
export function useLoad<T>(load: () => Promise<T>, deps: unknown[] = []): LoadState<T> {
  const [data, setData] = useState<T>();
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<Error>();
  const [attempt, setAttempt] = useState(0);
  const loadRef = useRef(load);
  loadRef.current = load;

  useEffect(() => {
    let active = true;
    setLoading(true);
    setError(undefined);
    loadRef.current().then(
      (value) => { if (active) { setData(value); setLoading(false); } },
      (err: Error) => { if (active) { setError(err); setLoading(false); } },
    );
    return () => { active = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, attempt]);

  const reload = useCallback(() => setAttempt((a) => a + 1), []);
  return { data, loading, error, reload };
}
