import { useEffect, useMemo, useState } from 'react';
import { api, errorMessage, isAbort, type LonLat, type Plan, type SavedRoute } from './api';
import { type PointRole, type Stop, viaSlot } from './route';

export type RouteDraft = {
  drawing: boolean;
  start: Stop | null;
  end: Stop | null;
  /** Stops on the way, in order. */
  via: LonLat[];
  /** Every point in order: start, stops on the way, destination (whichever are set). */
  points: LonLat[];
  /** The route along roads through `points`, once both ends are set and it's planned. */
  plan: Plan | null;
  planning: boolean;
  planError: string | null;
  saving: boolean;
  saveError: string | null;
  /** Whether another point would go over the server's limit. */
  full: boolean;
  begin: () => void;
  /** Stop drawing and drop the points. */
  stop: () => void;
  clear: () => void;
  setStart: (s: Stop | null) => void;
  setEnd: (s: Stop | null) => void;
  /** A click on the map: the start if there isn't one, else the destination, else a stop on the way. */
  addPoint: (p: LonLat) => void;
  /** A point dragged on the map. A dragged end is no longer the place it was found as. */
  movePoint: (role: PointRole, via: number, p: LonLat) => void;
  removeVia: (index: number) => void;
  /** Saves the route; null if it couldn't be (the reason is in `saveError`). Drawing stops on success. */
  save: (name: string | null) => Promise<(SavedRoute & { token: string }) | null>;
};

/**
 * A route being planned: its start and destination (found by name or postcode, or clicked), stops on the way, the plan along
 * roads (replanned as they change, briefly debounced, a newer plan cancelling an older one), and saving it.
 * `maxPoints` comes from the server; until it's known, the server's own check is the limit.
 */
export function useRouteDraft(maxPoints: number | undefined): RouteDraft {
  const [drawing, setDrawing] = useState(false);
  const [start, setStart] = useState<Stop | null>(null);
  const [end, setEnd] = useState<Stop | null>(null);
  const [via, setVia] = useState<LonLat[]>([]);
  const [plan, setPlan] = useState<Plan | null>(null);
  const [planning, setPlanning] = useState(false);
  const [planError, setPlanError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);

  const points = useMemo(
    () => [start?.at, ...via, end?.at].filter((p): p is LonLat => p !== undefined),
    [start, via, end],
  );
  const full = maxPoints !== undefined && points.length >= maxPoints;
  const ready = drawing && start !== null && end !== null;

  useEffect(() => {
    if (!ready) {
      setPlan(null);
      setPlanError(null);
      setPlanning(false);
      return;
    }
    const controller = new AbortController();
    setPlanning(true);
    const timer = setTimeout(() => {
      api.plan(points, controller.signal).then(
        (p) => { setPlan(p); setPlanError(null); setPlanning(false); },
        (e: unknown) => {
          if (isAbort(e)) return;
          setPlan(null);
          setPlanError(errorMessage(e as Error));
          setPlanning(false);
        },
      );
    }, 250);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [ready, points]);

  const reset = () => { setStart(null); setEnd(null); setVia([]); };

  return {
    drawing, start, end, via, points, plan, planning, planError, saving, saveError, full,
    begin: () => { reset(); setSaveError(null); setDrawing(true); },
    stop: () => { setDrawing(false); reset(); },
    clear: reset,
    setStart,
    setEnd,
    addPoint: (p) => {
      if (!start) setStart({ at: p, label: null });
      else if (!end) setEnd({ at: p, label: null });
      else if (!full) setVia((v) => { const i = viaSlot(start.at, v, end.at, p); return [...v.slice(0, i), p, ...v.slice(i)]; });
    },
    movePoint: (role, i, p) => {
      if (role === 'start') setStart({ at: p, label: null });
      else if (role === 'end') setEnd({ at: p, label: null });
      else setVia((v) => v.map((q, j) => (j === i ? p : q)));
    },
    removeVia: (i) => setVia((v) => v.filter((_, j) => j !== i)),
    save: async (name) => {
      setSaving(true);
      setSaveError(null);
      try {
        const saved = await api.saveRoute(points, name);
        setDrawing(false);
        reset();
        return saved;
      } catch (e) {
        setSaveError(errorMessage(e as Error));
        return null;
      } finally {
        setSaving(false);
      }
    },
  };
}
