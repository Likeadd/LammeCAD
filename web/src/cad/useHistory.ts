import { useCallback, useState } from 'react';

type History<T> = { past: T[]; present: T; future: T[] };

const LIMIT = 100;

function pushPast<T>(past: T[], item: T): T[] {
  const next = past.length >= LIMIT ? past.slice(past.length - LIMIT + 1) : past.slice();
  next.push(item);
  return next;
}

/** Undo/redo history with stable callbacks, backed by a single state object. */
export function useHistory<T>(initial: T) {
  const [history, setHistory] = useState<History<T>>(() => ({ past: [], present: initial, future: [] }));

  const setState = useCallback((updater: T | ((prev: T) => T)) => {
    setHistory((h) => ({
      ...h,
      present: typeof updater === 'function' ? (updater as (prev: T) => T)(h.present) : updater
    }));
  }, []);

  const commit = useCallback((next: T) => {
    setHistory((h) => ({ past: pushPast(h.past, h.present), present: next, future: [] }));
  }, []);

  const commitTransient = useCallback((original: T) => {
    setHistory((h) => ({ past: pushPast(h.past, original), present: h.present, future: [] }));
  }, []);

  const undo = useCallback(() => {
    setHistory((h) => {
      if (h.past.length === 0) return h;
      return {
        past: h.past.slice(0, -1),
        present: h.past[h.past.length - 1],
        future: [h.present, ...h.future].slice(0, LIMIT)
      };
    });
  }, []);

  const redo = useCallback(() => {
    setHistory((h) => {
      if (h.future.length === 0) return h;
      return {
        past: pushPast(h.past, h.present),
        present: h.future[0],
        future: h.future.slice(1)
      };
    });
  }, []);

  const reset = useCallback((next: T) => {
    setHistory({ past: [], present: next, future: [] });
  }, []);

  return {
    state: history.present,
    setState,
    commit,
    commitTransient,
    undo,
    redo,
    reset,
    canUndo: history.past.length > 0,
    canRedo: history.future.length > 0
  };
}
