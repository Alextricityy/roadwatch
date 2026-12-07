import { useEffect, useId, useRef, useState } from 'react';
import { api, errorMessage, isAbort, type LonLat, type Place } from '../lib/api';
import { reducedMotion } from '../lib/motion';
import { placeKind, placeLabel, searchable, type Stop } from '../lib/route';

type Props = {
  role: 'start' | 'end';
  stop: Stop | null;
  onSet: (stop: Stop | null) => void;
  /** A place was chosen: bring it into view. */
  onFound: (at: LonLat) => void;
  /** Where the map is now, so nearer places come first. */
  near: () => LonLat | null;
  autoFocus?: boolean;
};

type Status = { kind: 'idle' } | { kind: 'searching' } | { kind: 'none'; typed: string } | { kind: 'error'; message: string };

const LABEL = { start: 'Start', end: 'Destination' } as const;

/**
 * One end of a route: type a place's name or a postcode and choose from what's found, or click the map. An ARIA 1.2
 * combobox: arrows move through the places, Enter chooses (the first, if none is picked yet, so a postcode and Enter
 * is enough), Escape closes the list. A full postcode that's found is chosen without asking.
 */
export function StopField({ role, stop, onSet, onFound, near, autoFocus }: Props) {
  const [text, setText] = useState(stop?.label ?? '');
  // What to search for: set by typing only, so showing a chosen place's name doesn't search for it again.
  const [query, setQuery] = useState('');
  const [found, setFound] = useState<Place[]>([]);
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(-1);
  const [status, setStatus] = useState<Status>({ kind: 'idle' });
  const [attempt, setAttempt] = useState(0); // bumped by Enter before results are in: search now, then choose the first
  const urgent = useRef(false);
  const input = useRef<HTMLInputElement>(null);
  const list = useRef<HTMLUListElement>(null);
  const id = `stop-${role}`;
  const listId = useId();

  // Set from outside (a click or drag on the map, or "Start again"): show what it is now.
  useEffect(() => {
    setText(stop?.label ?? '');
    setQuery('');
    setFound([]);
    setOpen(false);
    setStatus({ kind: 'idle' });
  }, [stop]);

  useEffect(() => { if (autoFocus) input.current?.focus(); }, [autoFocus]);

  // On a phone the panel is the bottom of the screen: bring the list up into view when it opens.
  useEffect(() => {
    if (open) list.current?.scrollIntoView({ block: 'nearest', behavior: reducedMotion() ? 'auto' : 'smooth' });
  }, [open]);

  const choose = (p: Place) => {
    setOpen(false);
    onSet({ at: p.point, label: placeLabel(p) });
    onFound(p.point);
  };

  useEffect(() => {
    if (!searchable(query)) {
      setFound([]);
      setOpen(false);
      setStatus({ kind: 'idle' });
      return;
    }
    const controller = new AbortController();
    const chooseFirst = urgent.current;
    urgent.current = false;
    const timer = setTimeout(() => {
      setStatus({ kind: 'searching' });
      api.places(query.trim(), near(), controller.signal).then(
        (places) => {
          setFound(places);
          setActive(-1);
          const first = places[0];
          if (first && (chooseFirst || (places.length === 1 && first.kind === 'Postcode'))) {
            setStatus({ kind: 'idle' });
            choose(first);
            return;
          }
          setOpen(places.length > 0);
          setStatus(places.length > 0 ? { kind: 'idle' } : { kind: 'none', typed: query.trim() });
        },
        (e: unknown) => {
          if (isAbort(e)) return;
          setFound([]);
          setOpen(false);
          setStatus({ kind: 'error', message: errorMessage(e as Error) });
        },
      );
    }, chooseFirst ? 0 : 200);
    return () => { clearTimeout(timer); controller.abort(); };
    // near/choose are new closures each render; the search depends on what's typed alone.
  }, [query, attempt]);

  const onTheMap = stop !== null && stop.label === null && text === '';
  const message =
    status.kind === 'none' ? `Nothing called "${status.typed}" that we know of. Try a postcode, or click the map.`
    : status.kind === 'error' ? status.message
    : open ? null
    : onTheMap ? 'Pinned on the map. Drag the pin to move it.'
    : stop?.label && text === stop.label ? "Drag the pin if that's not quite the spot."
    : null;
  const activeId = open && active >= 0 ? `${listId}-${active}` : undefined;

  const onKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    const n = found.length;
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      if (n === 0) return;
      e.preventDefault();
      if (!open) { setOpen(true); setActive(e.key === 'ArrowDown' ? 0 : n - 1); return; }
      setActive((a) => (e.key === 'ArrowDown' ? (a + 1) % n : (a <= 0 ? n - 1 : a - 1)));
    } else if (e.key === 'Enter') {
      e.preventDefault();
      if (open && n > 0) choose(found[Math.max(active, 0)]!);
      else if (searchable(text)) { urgent.current = true; setQuery(text); setAttempt((a) => a + 1); }
    } else if (e.key === 'Escape' && open) {
      e.stopPropagation(); // close the list, not the planner
      setOpen(false);
      setActive(-1);
    }
  };

  return (
    <div className={`stop stop--${role}${stop ? ' is-set' : ''}${status.kind === 'error' || status.kind === 'none' ? ' is-error' : ''}`}>
      <label htmlFor={id} className="stop__label">
        <span className="stop__pin" aria-hidden="true">{role === 'start' ? 'A' : 'B'}</span>
        {LABEL[role]}
      </label>
      <div className="stop__box">
        <input
          ref={input}
          id={id}
          type="text"
          role="combobox"
          aria-autocomplete="list"
          aria-expanded={open}
          aria-controls={listId}
          aria-activedescendant={activeId}
          autoComplete="off"
          spellCheck={false}
          maxLength={100}
          value={text}
          placeholder={onTheMap ? 'Pinned on the map' : 'A place or postcode, or click the map'}
          aria-describedby={message ? `${id}-msg` : undefined}
          aria-invalid={status.kind === 'error' || undefined}
          onChange={(e) => { setText(e.target.value); setQuery(e.target.value); }}
          onKeyDown={onKeyDown}
          onBlur={() => setOpen(false)}
          onFocus={() => { if (found.length > 0 && text === query) setOpen(true); }}
        />
        {status.kind === 'searching' && <span className="stop__spinner" aria-hidden="true" />}
        {(stop || text) && (
          <button
            type="button"
            className="stop__clear"
            aria-label={`Clear the ${LABEL[role].toLowerCase()}`}
            onClick={() => { onSet(null); setText(''); setQuery(''); input.current?.focus(); }}
          >
            <svg width="14" height="14" viewBox="0 0 14 14" aria-hidden="true">
              <path d="M3 3l8 8M11 3l-8 8" stroke="currentColor" strokeWidth="2" strokeLinecap="round" />
            </svg>
          </button>
        )}
        <ul ref={list} id={listId} role="listbox" aria-label={`Places for the ${LABEL[role].toLowerCase()}`} className="places" hidden={!open}>
          {found.map((p, i) => (
            <li
              key={`${p.name}|${p.point.join(',')}`}
              id={`${listId}-${i}`}
              role="option"
              aria-selected={i === active}
              className={`place${i === active ? ' is-active' : ''}`}
              style={{ '--i': i } as React.CSSProperties}
              // Keep focus in the input, so choosing doesn't close the list first.
              onMouseDown={(e) => e.preventDefault()}
              onMouseMove={() => { if (i !== active) setActive(i); }}
              onClick={() => choose(p)}
            >
              <span className="place__name">{p.name}</span>
              <span className="place__kind">{placeKind(p)}</span>
            </li>
          ))}
        </ul>
      </div>
      <p id={`${id}-msg`} className="stop__msg" role={status.kind === 'error' ? 'alert' : undefined} aria-live="polite">
        {message}
        {open && <span className="visually-hidden">{found.length} {found.length === 1 ? 'place' : 'places'} found. Use the up and down arrows to choose.</span>}
      </p>
    </div>
  );
}
