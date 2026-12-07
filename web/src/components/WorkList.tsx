import type { CSSProperties } from 'react';
import type { WorkProps } from '../lib/api';
import { span } from '../lib/dates';
import { miles } from '../lib/units';
import { impactColour, impactLabel, titleCase } from '../lib/words';

type Props = {
  works: WorkProps[];
  /** The list's day and area. When it changes the list is redrawn, its first rows arriving one after another. */
  listKey: string;
  hovered: string | null;
  onHover: (ref: string | null) => void;
  onSelect: (ref: string) => void;
};

export function WorkList({ works, listKey, hovered, onHover, onSelect }: Props) {
  return (
    <ul key={listKey} className="works" onMouseLeave={() => onHover(null)}>
      {works.map((w, i) => (
        <li key={w.workReference} style={{ '--i': Math.min(i, 10) } as CSSProperties}>
          <button
            type="button"
            className={`work${w.alongM !== undefined ? ' work--along' : ''}${hovered === w.workReference ? ' is-hovered' : ''}`}
            onClick={() => onSelect(w.workReference)}
            onMouseEnter={() => onHover(w.workReference)}
            onFocus={() => onHover(w.workReference)}
            onBlur={() => onHover(null)}
          >
            {w.alongM !== undefined && (
              <span className="work__along">
                <span className="visually-hidden">{miles(w.alongM)} into the route: </span>
                <span aria-hidden="true">{alongShort(w.alongM)}</span>
              </span>
            )}
            <span className="work__impact">
              <ImpactSwatch impact={w.impact} />
              {impactLabel[w.impact]}
              {w.overrunning && <span className="tag">Overrunning</span>}
            </span>
            <span className="work__street">
              {titleCase(w.streetName) || 'Street not given'}
              {w.town && <span className="work__town">, {titleCase(w.town)}</span>}
            </span>
            <span className="work__meta">
              {span(w.actualStart ?? w.plannedStart, w.actualEnd ?? w.plannedEnd)}
              {w.promoter && `, by ${titleCase(w.promoter)}`}
            </span>
          </button>
        </li>
      ))}
    </ul>
  );
}

/** "5.7 mi" for the journey column; the full words are read out instead. */
const alongShort = (m: number) => `${miles(m).replace(/ miles?$/, '')} mi`;

export function ImpactSwatch({ impact }: { impact: WorkProps['impact'] }) {
  return <span className={`swatch${impact === 'Closure' ? ' is-closure' : ''}`} style={{ backgroundColor: impactColour[impact] }} aria-hidden="true" />;
}
