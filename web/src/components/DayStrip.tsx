import { type CSSProperties, type KeyboardEvent, useRef } from 'react';
import type { DayCount } from '../lib/api';
import { addDays, type IsoDay, longDate, shortDate, weekday } from '../lib/dates';
import { type Impact, impactColour, impactLabel } from '../lib/words';

type Props = {
  from: IsoDay;
  length: number;
  counts: DayCount[] | null;
  selected: IsoDay;
  today: IsoDay;
  /** Which impacts are being shown (off-road works can be hidden). */
  shownImpacts: readonly Impact[];
  onSelect: (day: IsoDay) => void;
  onShift: (weeks: number) => void;
};

// Stacked from the baseline up, worst at the bottom where bars line up and are easiest to compare.
const STACK: readonly Impact[] = ['Closure', 'High', 'Medium', 'Low', 'Unknown', 'None'];
const BAR_HEIGHT = 56;

export function DayStrip({ from, length, counts, selected, today, shownImpacts, onSelect, onShift }: Props) {
  const days = Array.from({ length }, (_, i) => addDays(from, i));
  const byDay = new Map(counts?.map((c) => [c.day, c]) ?? []);
  const stack = STACK.filter((i) => shownImpacts.includes(i));
  const totalOf = (d: IsoDay) => stack.reduce((n, i) => n + (byDay.get(d)?.byImpact[i] ?? 0), 0);
  const max = Math.max(1, ...days.map(totalOf));
  const buttons = useRef<(HTMLButtonElement | null)[]>([]);
  const selectedIndex = days.indexOf(selected);

  // Roving focus: arrow keys move the selection along the strip, like any radio group.
  const onKey = (e: KeyboardEvent, index: number) => {
    const step = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[e.key];
    const jump = e.key === 'Home' ? -index : e.key === 'End' ? length - 1 - index : step;
    if (jump === undefined) return;
    e.preventDefault();
    const next = Math.min(length - 1, Math.max(0, index + jump));
    onSelect(days[next]!);
    buttons.current[next]?.focus();
  };

  const describe = (d: IsoDay) => {
    const c = byDay.get(d);
    if (!c) return `${longDate(d)}: loading`;
    const parts = stack.filter((i) => (c.byImpact[i] ?? 0) > 0).map((i) => `${c.byImpact[i]} ${impactLabel[i].toLowerCase()}`);
    return `${longDate(d)}: ${parts.length ? parts.join(', ') : 'no works'}`;
  };

  return (
    <section className="strip" aria-label="Pick a day">
      <div className="strip__head">
        <h2 className="strip__range">
          {shortDate(days[0]!)} to {shortDate(days[length - 1]!)}
        </h2>
        <div className="strip__nav">
          <button type="button" className="icon-btn" onClick={() => onShift(-1)} aria-label="Show a week earlier">
            <Chevron dir="left" />
          </button>
          <button type="button" className="icon-btn" onClick={() => onShift(1)} aria-label="Show a week later">
            <Chevron dir="right" />
          </button>
        </div>
      </div>
      <div className="strip__days" role="radiogroup" aria-label="Day" style={{ '--n': length } as CSSProperties}>
        {/* The sign plate behind the chosen day: one element, so it glides from day to day. */}
        <span
          className="strip__plate"
          aria-hidden="true"
          hidden={selectedIndex < 0}
          style={{ '--at': Math.max(0, selectedIndex) } as CSSProperties}
        />
        {days.map((d, index) => {
          const isSelected = d === selected;
          const c = byDay.get(d);
          return (
            <button
              key={d}
              ref={(el) => { buttons.current[index] = el; }}
              type="button"
              role="radio"
              aria-checked={isSelected}
              aria-label={describe(d)}
              tabIndex={isSelected ? 0 : -1}
              className={`day${isSelected ? ' is-selected' : ''}${d === today ? ' is-today' : ''}${weekday(d) === 'Mon' && index > 0 ? ' is-monday' : ''}`}
              onClick={() => onSelect(d)}
              onKeyDown={(e) => onKey(e, index)}
            >
              {/* Keyed by the fortnight, so a new one's bars rise in, one day after another. */}
              <span key={from} className="day__bar" style={{ height: BAR_HEIGHT, '--d': index } as CSSProperties} aria-hidden="true">
                {c
                  ? stack.map((i) => {
                      const n = c.byImpact[i] ?? 0;
                      if (!n) return null;
                      return (
                        <span
                          key={i}
                          className={`day__seg${i === 'Closure' ? ' is-closure' : ''}`}
                          style={{ height: Math.max(2, (n / max) * BAR_HEIGHT), backgroundColor: impactColour[i] }}
                        />
                      );
                    })
                  : <span className="day__seg is-loading" />}
              </span>
              <span className="day__name" aria-hidden="true">{weekday(d).slice(0, 2)}</span>
              <span className="day__num" aria-hidden="true">{Number(d.slice(8))}</span>
              {c && (
                <span className="day__tip" aria-hidden="true">
                  <strong>{longDate(d)}</strong>
                  {totalOf(d) === 0 ? (
                    <span>No works</span>
                  ) : (
                    stack.map((i) => (c.byImpact[i] ?? 0) > 0 && (
                      <span key={i} className="day__tip-row">
                        <span className={`swatch${i === 'Closure' ? ' is-closure' : ''}`} style={{ backgroundColor: impactColour[i] }} />
                        {impactLabel[i]}
                        <span className="day__tip-n">{c.byImpact[i]}</span>
                      </span>
                    ))
                  )}
                </span>
              )}
            </button>
          );
        })}
      </div>
    </section>
  );
}

export function Chevron({ dir }: { dir: 'left' | 'right' }) {
  return (
    <svg width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
      <path d={dir === 'left' ? 'M10 3 5 8l5 5' : 'M6 3l5 5-5 5'} fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  );
}
