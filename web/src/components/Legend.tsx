import { useState } from 'react';
import { type Impact, impactColour, impactLabel } from '../lib/words';

/** The map's key: every colour it uses, plus the two marks that aren't colours (barrier stripes, overrun ring). */
export function Legend({ impacts, route }: { impacts: readonly Impact[]; route: boolean }) {
  // Open on wide screens; on a phone it would cover too much of a small map.
  const [open] = useState(() => matchMedia('(min-width: 761px)').matches);
  return (
    <details className="legend" open={open}>
      <summary>Key</summary>
      <ul>
        {route && (
          <li>
            <span className="swatch is-route" aria-hidden="true" />
            Your route
          </li>
        )}
        {impacts.filter((i) => i !== 'Unknown').map((i) => (
          <li key={i}>
            <span className={`swatch${i === 'Closure' ? ' is-closure' : ''}`} style={{ backgroundColor: impactColour[i] }} aria-hidden="true" />
            {impactLabel[i]}
          </li>
        ))}
        <li>
          <span className="swatch is-overrun" aria-hidden="true" />
          Overrunning
        </li>
      </ul>
    </details>
  );
}
