import { isIsoDay, type IsoDay } from './dates';

// What's on screen lives in the URL so any view can be shared:
//   /?day=2026-11-16&work=RF102BT0501000034598#map=13/50.6312/-1.251

export type View = { zoom: number; lat: number; lon: number };
export type UrlState = { day: IsoDay | null; work: string | null; view: View | null };

export function parseUrl(search: string, hash: string): UrlState {
  const q = new URLSearchParams(search);
  const day = q.get('day');
  const work = q.get('work');
  return {
    day: isIsoDay(day) ? day : null,
    work: work && /^[A-Za-z0-9-]{1,64}$/.test(work) ? work : null,
    view: parseView(hash),
  };
}

export function parseView(hash: string): View | null {
  const m = /^#map=(-?\d+(?:\.\d+)?)\/(-?\d+(?:\.\d+)?)\/(-?\d+(?:\.\d+)?)$/.exec(hash);
  if (!m) return null;
  const [zoom, lat, lon] = [Number(m[1]), Number(m[2]), Number(m[3])];
  if (zoom < 0 || zoom > 22 || Math.abs(lat) > 85 || Math.abs(lon) > 180) return null;
  return { zoom, lat, lon };
}

const trim = (n: number, places: number) => String(Number(n.toFixed(places)));

/** The query and hash for a state (the path is left alone). */
export function formatUrl(s: { day: IsoDay | null; work: string | null; view: View }): string {
  const q = new URLSearchParams();
  if (s.day) q.set('day', s.day);
  if (s.work) q.set('work', s.work);
  const query = q.toString();
  const { zoom, lat, lon } = s.view;
  return `${query ? `?${query}` : ''}#map=${trim(zoom, 2)}/${trim(lat, 4)}/${trim(lon, 4)}`;
}
