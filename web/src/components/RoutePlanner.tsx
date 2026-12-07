import { useEffect, useRef, useState } from 'react';
import type { LonLat, RouteRules } from '../lib/api';
import { days, duration, miles } from '../lib/units';
import type { RouteDraft } from '../lib/useRouteDraft';
import { Chevron } from './DayStrip';
import { StopField } from './StopField';

type Props = {
  draft: RouteDraft;
  /** The server's rules for routes; null until they've loaded. */
  rules: RouteRules | null;
  onSave: (name: string | null) => void;
  onCancel: () => void;
  onFound: (at: LonLat) => void;
  /** Where the map is now, so searches find nearer places first. */
  near: () => LonLat | null;
};

/** Planning a route: start and destination found by name or postcode, or clicked; stops on the way; then save it. */
export function RoutePlanner({ draft, rules, onSave, onCancel, onFound, near }: Props) {
  const [name, setName] = useState('');
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => heading.current?.focus(), []);

  const both = draft.start !== null && draft.end !== null;
  const canSave = draft.plan !== null && !draft.planning && !draft.saving && both;

  return (
    <section className="planner" aria-labelledby="planner-h">
      <button type="button" className="back" onClick={onCancel}>
        <Chevron dir="left" /> Back to the map
      </button>
      <h2 id="planner-h" ref={heading} tabIndex={-1}>Plan your route</h2>

      <div className="planner__stops">
        <StopField role="start" stop={draft.start} onSet={draft.setStart} onFound={onFound} near={near} />
        {draft.via.length > 0 && (
          <ol className="vias" aria-label="Stops on the way">
            {draft.via.map((_, i) => (
              <li key={i} className="via">
                <span className="via__dot" aria-hidden="true" />
                Stop on the way {draft.via.length > 1 ? i + 1 : ''}
                <button type="button" className="link-btn" onClick={() => draft.removeVia(i)}>
                  Remove<span className="visually-hidden"> stop {i + 1}</span>
                </button>
              </li>
            ))}
          </ol>
        )}
        <StopField role="end" stop={draft.end} onSet={draft.setEnd} onFound={onFound} near={near} />
      </div>

      <div className="planner__result" aria-live="polite">
        {!both && <p className="muted">Search for a place or postcode for each end, or click the map where you start and finish.</p>}
        {both && draft.planning && <p className="muted">Finding the roads…</p>}
        {both && !draft.planning && draft.plan && (
          <p className="planner__summary">
            <strong>{miles(draft.plan.lengthM)}</strong>
            <span>{duration(draft.plan.durationS)} in normal traffic</span>
          </p>
        )}
        {both && !draft.planError && (
          <p className="hint">
            {draft.full ? "That's the most stops a route can have." : 'To use different roads, click the map to add a stop on the way.'}
          </p>
        )}
      </div>
      {draft.planError && <p className="notice" role="alert">{draft.planError}</p>}

      <label className="field">
        <span>Name <span className="muted">(optional)</span></span>
        <input type="text" value={name} maxLength={rules?.maxNameLength} placeholder="Commute" onChange={(e) => setName(e.target.value)} />
      </label>

      <p className="hint">
        There's no account. Saving gives you a private link: anyone with it can see this route, so share it with
        care. You can delete the route at any time{rules && `, and it's deleted for you if nobody opens it for ${days(rules.expireAfterDays)}`}.
      </p>
      {draft.saveError && <p className="notice" role="alert">{draft.saveError}</p>}

      <div className="actions">
        <button type="button" className="btn btn--primary" disabled={!canSave} onClick={() => onSave(name.trim() || null)}>
          <span>{draft.saving ? 'Saving…' : 'Save route'}</span>
        </button>
        {(draft.start || draft.end) && <button type="button" className="btn" onClick={draft.clear}><span>Start again</span></button>}
      </div>
    </section>
  );
}
