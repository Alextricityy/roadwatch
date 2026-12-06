import { useEffect, useRef, useState } from 'react';
import type { LonLat, Plan, RouteRules } from '../lib/api';
import { days, duration, miles } from '../lib/units';

type Props = {
  points: LonLat[];
  plan: Plan | null;
  planning: boolean;
  planError: string | null;
  saving: boolean;
  saveError: string | null;
  /** The server's rules for routes; null until they've loaded. */
  rules: RouteRules | null;
  onRemovePoint: (index: number) => void;
  onClear: () => void;
  onSave: (name: string | null) => void;
  onCancel: () => void;
};

export function RouteDraw({ points, plan, planning, planError, saving, saveError, rules, onRemovePoint, onClear, onSave, onCancel }: Props) {
  const [name, setName] = useState('');
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => heading.current?.focus(), []);

  const label = (i: number) => (i === 0 ? 'Start' : i === points.length - 1 ? 'End' : 'Via');
  const canSave = plan !== null && !planning && !saving && points.length >= 2;

  return (
    <section className="draw" aria-labelledby="draw-h">
      <h2 id="draw-h" ref={heading} tabIndex={-1}>Draw your route</h2>
      <p className="muted">
        Click the map where you start, then where you're going. Add points in between to pick the roads you use,
        and drag a point to move it.
      </p>

      {points.length > 0 && (
        <ol className="points">
          {points.map((_, i) => (
            <li key={i}>
              <span className={`waypoint${i === 0 ? ' is-start' : i === points.length - 1 && points.length > 1 ? ' is-end' : ''}`} aria-hidden="true">
                {i + 1}
              </span>
              <span>{label(i)}</span>
              <button type="button" className="link-btn" onClick={() => onRemovePoint(i)} aria-label={`Remove point ${i + 1} (${label(i).toLowerCase()})`}>
                Remove
              </button>
            </li>
          ))}
        </ol>
      )}

      <p className="draw__status" aria-live="polite">
        {points.length === 0 && 'No points yet.'}
        {points.length === 1 && 'Now click where you finish.'}
        {points.length >= 2 && planning && 'Finding the roads…'}
        {points.length >= 2 && !planning && plan && (
          <><strong>{miles(plan.lengthM)}</strong>, {duration(plan.durationS)} in normal traffic</>
        )}
      </p>
      {planError && <p className="notice" role="alert">{planError}</p>}
      {rules && points.length >= rules.maxPoints && <p className="hint">That's the most points a route can have.</p>}

      <label className="field">
        <span>Name <span className="muted">(optional)</span></span>
        <input type="text" value={name} maxLength={rules?.maxNameLength} placeholder="Commute" onChange={(e) => setName(e.target.value)} />
      </label>

      <p className="hint">
        There's no account. Saving gives you a private link: anyone with it can see this route, so share it with
        care. You can delete the route at any time{rules && `, and it's deleted for you if nobody opens it for ${days(rules.expireAfterDays)}`}.
      </p>
      {saveError && <p className="notice" role="alert">{saveError}</p>}

      <div className="actions">
        <button type="button" className="btn btn--primary" disabled={!canSave} onClick={() => onSave(name.trim() || null)}>
          {saving ? 'Saving…' : 'Save route'}
        </button>
        {points.length > 0 && <button type="button" className="btn" onClick={onClear}>Start again</button>}
        <button type="button" className="link-btn" onClick={onCancel}>Cancel</button>
      </div>
    </section>
  );
}
