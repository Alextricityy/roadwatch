import { useEffect, useRef, useState } from 'react';
import { api, errorMessage, isAbort, type LonLat, NotFound } from '../lib/api';
import { normalisePostcode, type Stop } from '../lib/route';

type Props = {
  role: 'start' | 'end';
  stop: Stop | null;
  onSet: (stop: Stop | null) => void;
  /** A postcode was found: bring it into view. */
  onFound: (at: LonLat) => void;
  autoFocus?: boolean;
};

type Status = { kind: 'idle' } | { kind: 'looking'; postcode: string } | { kind: 'error'; message: string };

const LABEL = { start: 'Start', end: 'Destination' } as const;

/**
 * One end of a route: type a postcode, or click the map. A complete postcode is looked up as soon as it's typed
 * (Enter looks it up straight away, or says why it isn't one).
 */
export function StopField({ role, stop, onSet, onFound, autoFocus }: Props) {
  const [text, setText] = useState(stop?.postcode ?? '');
  const [status, setStatus] = useState<Status>({ kind: 'idle' });
  const [attempt, setAttempt] = useState(0); // bumped by Enter: look up now, without the typing pause
  const urgent = useRef(false);
  const input = useRef<HTMLInputElement>(null);
  const id = `stop-${role}`;

  // Set from outside (a click or drag on the map, or "Start again"): show what it is now.
  useEffect(() => {
    setText(stop?.postcode ?? '');
    setStatus({ kind: 'idle' });
  }, [stop]);

  useEffect(() => { if (autoFocus) input.current?.focus(); }, [autoFocus]);

  const postcode = normalisePostcode(text);
  useEffect(() => {
    if (!postcode || postcode === stop?.postcode) return;
    const controller = new AbortController();
    const delay = urgent.current ? 0 : 450;
    urgent.current = false;
    const timer = setTimeout(() => {
      setStatus({ kind: 'looking', postcode });
      api.postcode(postcode, controller.signal).then(
        (found) => {
          setStatus({ kind: 'idle' });
          onSet({ at: found.point, postcode: found.postcode });
          onFound(found.point);
        },
        (e: unknown) => {
          if (isAbort(e)) return;
          setStatus({
            kind: 'error',
            message: e instanceof NotFound
              ? `${postcode} isn't a postcode we know. Check it, or click the map instead.`
              : errorMessage(e as Error),
          });
        },
      );
    }, delay);
    return () => { clearTimeout(timer); controller.abort(); };
    // onSet/onFound are new closures each render; the lookup depends on the postcode alone.
  }, [postcode, attempt]);

  const onTheMap = stop !== null && stop.postcode === null && text === '';
  const message =
    status.kind === 'looking' ? `Finding ${status.postcode}…`
    : status.kind === 'error' ? status.message
    : onTheMap ? 'Pinned on the map. Drag the pin to move it.'
    : stop?.postcode ? `${stop.postcode}, at its centre. Drag the pin if that's not quite right.`
    : null;

  return (
    <div className={`stop stop--${role}${stop ? ' is-set' : ''}${status.kind === 'error' ? ' is-error' : ''}`}>
      <label htmlFor={id} className="stop__label">
        <span className="stop__pin" aria-hidden="true">{role === 'start' ? 'A' : 'B'}</span>
        {LABEL[role]}
      </label>
      <div className="stop__box">
        <input
          ref={input}
          id={id}
          type="text"
          inputMode="text"
          autoComplete="postal-code"
          autoCapitalize="characters"
          spellCheck={false}
          maxLength={16}
          value={text}
          placeholder={onTheMap ? 'Pinned on the map' : 'Postcode, or click the map'}
          aria-describedby={message ? `${id}-msg` : undefined}
          aria-invalid={status.kind === 'error' || undefined}
          onChange={(e) => { setText(e.target.value); if (status.kind === 'error') setStatus({ kind: 'idle' }); }}
          onKeyDown={(e) => {
            if (e.key !== 'Enter') return;
            e.preventDefault();
            if (!text.trim()) return;
            if (!postcode) setStatus({ kind: 'error', message: 'Enter a full postcode, like PO30 1AE.' });
            else { urgent.current = true; setAttempt((n) => n + 1); }
          }}
        />
        {(stop || text) && (
          <button
            type="button"
            className="stop__clear"
            aria-label={`Clear the ${LABEL[role].toLowerCase()}`}
            onClick={() => { onSet(null); setText(''); setStatus({ kind: 'idle' }); input.current?.focus(); }}
          >
            <svg width="14" height="14" viewBox="0 0 14 14" aria-hidden="true">
              <path d="M3 3l8 8M11 3l-8 8" stroke="currentColor" strokeWidth="2" strokeLinecap="round" />
            </svg>
          </button>
        )}
      </div>
      <p id={`${id}-msg`} className="stop__msg" role={status.kind === 'error' ? 'alert' : undefined} aria-live="polite">
        {message}
      </p>
    </div>
  );
}
