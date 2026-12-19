import { useCallback, useRef, useState } from "react";

/**
 * Per-item double-submit guard. `run(id, fn)` ignores calls while the same id is in flight; the ref check is
 * synchronous, so a fast double click can't start two requests before React re-renders.
 * @returns {{ isPending: (id: string|number) => boolean, run: (id: string|number, fn: () => Promise<unknown>) => Promise<void> }}
 */
export function usePendingGuard() {
  const inFlight = useRef(new Set());
  const [pending, setPending] = useState(() => new Set());

  const run = useCallback(async (id, fn) => {
    if (inFlight.current.has(id)) return;
    inFlight.current.add(id);
    setPending(new Set(inFlight.current));
    try {
      await fn();
    } finally {
      inFlight.current.delete(id);
      setPending(new Set(inFlight.current));
    }
  }, []);

  const isPending = useCallback((id) => pending.has(id), [pending]);
  return { isPending, run };
}
