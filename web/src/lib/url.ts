import { isIsoDay, type IsoDay } from './dates';

// What's on screen lives in the URL so any view can be shared:
//   /?day=2026-11-16&work=RF102BT0501000034598#route=TOKEN&map=13/50.6312/-1.251
// A route's secret token goes in the fragment (after #), which browsers never send to a server: it stays out of
// server logs and referrers. The API gets it in a header instead.

export type View = { zoom: number; lat: number; lon: number };
export type UrlState = { day: IsoDay | null; work: string | null; route: string | null; view: View | null };

const token = /^[A-Za-z0-9_-]{8,64}$/;

export function parseUrl(search: string, hash: string): UrlState {
  const q = new URLSearchParams(search);
  const h = new URLSearchParams(hash.replace(/^#/, ''));
  const day = q.get('day');
  const work = q.get('work');
  const route = h.get('route');
  return {
    day: isIsoDay(day) ? day : null,
    work: work && /^[A-Za-z0-9-]{1,64}$/.test(work) ? work : null,
    route: route && token.test(route) ? route : null,
    view: parseView(h.get('map')),
  };
}

export function parseView(map: string | null): View | null {
  const m = /^(-?\d+(?:\.\d+)?)\/(-?\d+(?:\.\d+)?)\/(-?\d+(?:\.\d+)?)$/.exec(map ?? '');
  if (!m) return null;
  const [zoom, lat, lon] = [Number(m[1]), Number(m[2]), Number(m[3])];
  if (zoom < 0 || zoom > 22 || Math.abs(lat) > 85 || Math.abs(lon) > 180) return null;
  return { zoom, lat, lon };
}

const trim = (n: number, places: number) => String(Number(n.toFixed(places)));

/** The query and fragment for a state (the path is left alone). */
export function formatUrl(s: { day: IsoDay | null; work: string | null; route: string | null; view: View }): string {
  const q = new URLSearchParams();
  if (s.day) q.set('day', s.day);
  if (s.work) q.set('work', s.work);
  const query = q.toString();
  const { zoom, lat, lon } = s.view;
  const map = `map=${trim(zoom, 2)}/${trim(lat, 4)}/${trim(lon, 4)}`;
  return `${query ? `?${query}` : ''}#${s.route ? `route=${s.route}&` : ''}${map}`;
}

/** A link to a saved route, for sharing or bookmarking. */
export const routeLink = (origin: string, routeToken: string) => `${origin}/#route=${routeToken}`;
