import { useEffect, useId, useRef, useState } from 'react';
import { shortDateYear, ukDayOf } from '../lib/dates';
import type { MyRoute } from '../lib/myRoutes';

type ListProps = {
  routes: MyRoute[];
  demo: { token: string; name: string } | null;
  /** The route open now, if any. */
  current: string | null;
  onOpen: (token: string) => void;
  onForget: (token: string) => void;
};

const nameOf = (r: MyRoute) => r.name ?? `Route saved ${shortDateYear(ukDayOf(r.savedAt))}`;

/** Routes saved in this browser, then the demo. Each opens with one click; removing one here only forgets it. */
export function RouteList({ routes, demo, current, onOpen, onForget }: ListProps) {
  return (
    <ul className="myroutes">
      {routes.map((r) => (
        <li key={r.token} className="myroute">
          <a
            href={`#route=${r.token}`}
            className="myroute__open"
            aria-current={r.token === current ? 'true' : undefined}
            onClick={(e) => { e.preventDefault(); onOpen(r.token); }}
          >
            <span className="myroute__line" aria-hidden="true" />
            <span className="myroute__name">{nameOf(r)}</span>
            <span className="myroute__when">Saved {shortDateYear(ukDayOf(r.savedAt))}</span>
          </a>
          <button type="button" className="myroute__forget" onClick={() => onForget(r.token)} aria-label={`Remove ${nameOf(r)} from this browser`} title="Remove from this browser">
            <svg width="14" height="14" viewBox="0 0 14 14" aria-hidden="true">
              <path d="M3 3l8 8M11 3l-8 8" stroke="currentColor" strokeWidth="2" strokeLinecap="round" />
            </svg>
          </button>
        </li>
      ))}
      {demo && (
        <li className="myroute myroute--demo">
          <a
            href={`#route=${demo.token}`}
            className="myroute__open"
            aria-current={demo.token === current ? 'true' : undefined}
            onClick={(e) => { e.preventDefault(); onOpen(demo.token); }}
          >
            <span className="myroute__line" aria-hidden="true" />
            <span className="myroute__name">{demo.name}</span>
            <span className="myroute__when">Demo route</span>
          </a>
        </li>
      )}
    </ul>
  );
}

type MenuProps = ListProps & { onPlan: () => void };

/** "Your routes" in the masthead, so saved routes are a click away from any view. */
export function RoutesMenu({ onPlan, ...list }: MenuProps) {
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  const panel = useRef<HTMLDivElement>(null);
  const id = useId();

  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      e.stopPropagation();
      setOpen(false);
      button.current?.focus();
    };
    const onDown = (e: PointerEvent) => {
      const t = e.target as Node;
      if (!panel.current?.contains(t) && !button.current?.contains(t)) setOpen(false);
    };
    addEventListener('keydown', onKey, true);
    addEventListener('pointerdown', onDown);
    panel.current?.querySelector<HTMLElement>('a, button')?.focus();
    return () => { removeEventListener('keydown', onKey, true); removeEventListener('pointerdown', onDown); };
  }, [open]);

  const close = (then: () => void) => () => { setOpen(false); then(); };
  const count = list.routes.length;

  return (
    <div className="routesmenu">
      <button
        ref={button}
        type="button"
        className={`routesmenu__btn${open ? ' is-open' : ''}`}
        aria-expanded={open}
        aria-controls={id}
        onClick={() => setOpen((o) => !o)}
      >
        Your routes
        {count > 0 && <span className="routesmenu__count" aria-label={`(${count} saved)`}>{count}</span>}
      </button>
      <div ref={panel} id={id} className="routesmenu__panel" hidden={!open}>
        {count === 0 && <p className="muted">Routes you save are kept in this browser and listed here.</p>}
        <RouteList {...list} onOpen={(t) => { setOpen(false); list.onOpen(t); }} />
        <button type="button" className="btn btn--primary btn--block" onClick={close(onPlan)}><span>Plan a new route</span></button>
      </div>
    </div>
  );
}
