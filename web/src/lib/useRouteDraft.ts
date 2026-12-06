import { useEffect, useState } from 'react';
import { api, errorMessage, isAbort, type LonLat, type Plan, type SavedRoute } from './api';

export type RouteDraft = {
  drawing: boolean;
  points: LonLat[];
  /** The route along roads through `points`, once planned. */
  plan: Plan | null;
  planning: boolean;
  planError: string | null;
  saving: boolean;
  saveError: string | null;
  start: () => void;
  /** Stop drawing and drop the points. */
  stop: () => void;
  clear: () => void;
  addPoint: (p: LonLat) => void;
  movePoint: (index: number, p: LonLat) => void;
  removePoint: (index: number) => void;
  /** Saves the route; null if it couldn't be (the reason is in `saveError`). Drawing stops on success. */
  save: (name: string | null) => Promise<(SavedRoute & { token: string }) | null>;
};

/**
 * A route being drawn: its points, the plan along roads (replanned as the points change, briefly debounced, a
 * newer plan cancelling an older one), and saving it. `maxPoints` comes from the server; until it's known, the
 * server's own check is the limit.
 */
export function useRouteDraft(maxPoints: number | undefined): RouteDraft {
  const [drawing, setDrawing] = useState(false);
  const [points, setPoints] = useState<LonLat[]>([]);
  const [plan, setPlan] = useState<Plan | null>(null);
  const [planning, setPlanning] = useState(false);
  const [planError, setPlanError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);

  useEffect(() => {
    if (!drawing || points.length < 2) {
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
  }, [drawing, points]);

  return {
    drawing, points, plan, planning, planError, saving, saveError,
    start: () => { setPoints([]); setSaveError(null); setDrawing(true); },
    stop: () => { setDrawing(false); setPoints([]); },
    clear: () => setPoints([]),
    addPoint: (p) => setPoints((d) => (maxPoints !== undefined && d.length >= maxPoints ? d : [...d, p])),
    movePoint: (i, p) => setPoints((d) => d.map((q, j) => (j === i ? p : q))),
    removePoint: (i) => setPoints((d) => d.filter((_, j) => j !== i)),
    save: async (name) => {
      setSaving(true);
      setSaveError(null);
      try {
        const saved = await api.saveRoute(points, name);
        setDrawing(false);
        setPoints([]);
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
