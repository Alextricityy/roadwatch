import type { WorkProps } from '../lib/api';
import { span } from '../lib/dates';
import { impactColour, impactLabel, titleCase } from '../lib/words';

type Props = {
  works: WorkProps[];
  hovered: string | null;
  onHover: (ref: string | null) => void;
  onSelect: (ref: string) => void;
};

export function WorkList({ works, hovered, onHover, onSelect }: Props) {
  return (
    <ul className="works" onMouseLeave={() => onHover(null)}>
      {works.map((w) => (
        <li key={w.workReference}>
          <button
            type="button"
            className={`work${hovered === w.workReference ? ' is-hovered' : ''}`}
            onClick={() => onSelect(w.workReference)}
            onMouseEnter={() => onHover(w.workReference)}
            onFocus={() => onHover(w.workReference)}
            onBlur={() => onHover(null)}
          >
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
              {titleCase(w.promoter) || 'Promoter not given'}. {span(w.actualStart ?? w.plannedStart, w.actualEnd ?? w.plannedEnd)}
            </span>
          </button>
        </li>
      ))}
    </ul>
  );
}

export function ImpactSwatch({ impact }: { impact: WorkProps['impact'] }) {
  return <span className={`swatch${impact === 'Closure' ? ' is-closure' : ''}`} style={{ backgroundColor: impactColour[impact] }} aria-hidden="true" />;
}
