import { useState } from 'react';
import { api, type SavedRoute } from '../lib/api';
import { duration, miles } from '../lib/units';
import { routeLink } from '../lib/url';

type Props = {
  token: string;
  route: SavedRoute | null;
  error: string | null;
  justSaved: boolean;
  onClose: () => void;
  onDeleted: () => void;
};

/** The top of a saved route's panel: what it is, its link, and deleting it. */
export function RouteHeader({ token, route, error, justSaved, onClose, onDeleted }: Props) {
  const [copied, setCopied] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState<string | null>(null);
  const link = routeLink(location.origin, token);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(link);
      setCopied(true);
      setTimeout(() => setCopied(false), 2500);
    } catch {
      setCopied(false);
    }
  };

  const remove = async () => {
    setDeleting(true);
    setDeleteError(null);
    try {
      await api.deleteRoute(token);
      onDeleted();
    } catch (e) {
      setDeleteError(`Couldn't delete the route: ${(e as Error).message}`);
      setDeleting(false);
    }
  };

  if (error) {
    return (
      <section className="routehead">
        <p className="notice" role="alert">{error}</p>
        <div className="actions"><button type="button" className="btn" onClick={onClose}>Back to the map</button></div>
      </section>
    );
  }

  return (
    <section className="routehead" aria-labelledby="route-h">
      <div className="routehead__title">
        <h2 id="route-h">{route ? (route.name ?? 'Your route') : 'Loading the route…'}</h2>
        {route?.isDemo && <span className="tag">Demo</span>}
      </div>
      {route && (
        <p className="muted">
          {miles(route.lengthM)}, {duration(route.durationS)}. Works within {route.bufferM} m of the route are on it.
        </p>
      )}

      {justSaved && (
        <p className="notice">
          Saved. This page's link is the only way back to your route, so bookmark it or copy it. It's also kept in
          this browser.
        </p>
      )}

      <div className="actions">
        <button type="button" className="btn" onClick={copy}>{copied ? 'Link copied' : 'Copy link'}</button>
        {route && !route.isDemo && !confirming && (
          <button type="button" className="btn" onClick={() => setConfirming(true)}>Delete route</button>
        )}
        <button type="button" className="link-btn" onClick={onClose}>Close route</button>
      </div>

      {confirming && (
        <div className="confirm" role="group" aria-label="Confirm deleting">
          <p>Delete this route for good? Its link will stop working.</p>
          <div className="actions">
            <button type="button" className="btn btn--danger" onClick={remove} disabled={deleting}>
              {deleting ? 'Deleting…' : 'Delete route'}
            </button>
            <button type="button" className="link-btn" onClick={() => setConfirming(false)}>Keep it</button>
          </div>
          {deleteError && <p className="notice" role="alert">{deleteError}</p>}
        </div>
      )}
    </section>
  );
}
