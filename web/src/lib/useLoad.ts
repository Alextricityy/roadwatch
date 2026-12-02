import { useEffect, useState } from 'react';
import { isAbort } from './api';

export type Loaded<T> = { data: T | null; error: Error | null; loading: boolean; retry: () => void };

/**
 * Runs `load` whenever `deps` change, cancelling the one before (so a fast pan never shows an older area's answer).
 * `load` null means nothing to load. With keepPrevious, the last answer stays on screen while the next one loads.
 */
export function useLoad<T>(
  load: ((signal: AbortSignal) => Promise<T>) | null,
  deps: readonly unknown[],
  { keepPrevious = false } = {},
): Loaded<T> {
  const [state, setState] = useState<Omit<Loaded<T>, 'retry'>>({ data: null, error: null, loading: false });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (!load) {
      setState({ data: null, error: null, loading: false });
      return;
    }
    const controller = new AbortController();
    setState((s) => ({ data: keepPrevious ? s.data : null, error: null, loading: true }));
    load(controller.signal).then(
      (data) => setState({ data, error: null, loading: false }),
      (e: unknown) => {
        if (isAbort(e)) return;
        setState((s) => ({ data: s.data, error: e instanceof Error ? e : new Error(String(e)), loading: false }));
      },
    );
    return () => controller.abort();
    // `load` is a new closure every render; what it loads is decided by `deps`.
  }, [...deps, attempt]);

  return { ...state, retry: () => setAttempt((n) => n + 1) };
}
