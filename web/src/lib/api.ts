import type { Feature, FeatureCollection, Geometry, LineString, Polygon } from 'geojson';
import type { IsoDay } from './dates';
import type { Impact } from './words';

export type WorkProps = {
  workReference: string;
  streetName: string | null;
  town: string | null;
  promoter: string | null;
  trafficManagement: string | null;
  impact: Impact;
  workStatus: string | null;
  workCategory: string | null;
  plannedStart: string | null;
  plannedEnd: string | null;
  actualStart: string | null;
  actualEnd: string | null;
  overrunning: boolean;
  /** On a route: metres from its start. */
  alongM?: number;
};

export type TimelineEntry = { at: string; eventType: string; trafficManagement: string | null; impact: Impact };

export type WorkDetailProps = WorkProps & {
  highwayAuthority: string;
  permitReference: string | null;
  permitStatus: string | null;
  roadCategory: number | null;
  timeline: TimelineEntry[];
};

export type Works = FeatureCollection<Geometry, WorkProps>;
export type WorkDetail = Feature<Geometry, WorkDetailProps>;
export type DayCount = { day: IsoDay; total: number; byImpact: Partial<Record<Impact, number>> };
export type Bounds = { minLon: number; minLat: number; maxLon: number; maxLat: number };
export type Authority = { name: string; swaCode: string; works: number; bounds: Bounds | null };
export type Summary = {
  events: number;
  works: number;
  latestEvent: string | null;
  authorities: Authority[];
  demoRoute: { token: string; name: string } | null;
  routeRules: RouteRules;
};

/** The server's rules for saved routes, so the app doesn't keep its own copies. */
export type RouteRules = { maxPoints: number; maxNameLength: number; expireAfterDays: number };

/** [longitude, latitude] */
export type LonLat = [number, number];

/** A place found by name or postcode. `detail` is the town or county it's in, when there's one to say. */
export type Place = { name: string; kind: string; detail: string | null; point: LonLat };
export type Plan = { line: LineString; lengthM: number; durationS: number };
export type SavedRoute = Plan & {
  name: string | null;
  isDemo: boolean;
  bufferM: number;
  createdAt: string;
  waypoints: LonLat[];
  corridor: Polygon;
};

/** minLon,minLat,maxLon,maxLat in WGS84. */
export type Bbox = string;

export class NotFound extends Error {}

/** A request the API understood but refused, with its reason in words (e.g. "Point 2 is too far from a road."). */
export class Refused extends Error {}

async function call<T>(method: string, path: string, opts: { signal?: AbortSignal; body?: unknown; token?: string } = {}): Promise<T> {
  const headers: Record<string, string> = { accept: 'application/json, application/geo+json' };
  if (opts.body !== undefined) headers['content-type'] = 'application/json';
  if (opts.token) headers['route-token'] = opts.token;
  const res = await fetch(path, {
    method,
    signal: opts.signal,
    headers,
    body: opts.body === undefined ? undefined : JSON.stringify(opts.body),
  });
  if (res.status === 404) throw new NotFound(path);
  if (res.status === 429) throw new Refused('Too many requests. Wait a minute and try again.');
  if (!res.ok) {
    const problem = (await res.json().catch(() => null)) as { detail?: string } | null;
    if (res.status < 500 && problem?.detail) throw new Refused(problem.detail);
    throw new Error(`${res.status} ${res.statusText} from ${path}`);
  }
  return (res.status === 204 ? undefined : await res.json()) as T;
}

const get = <T>(path: string, signal?: AbortSignal, token?: string) => call<T>('GET', path, { signal, token });

export const api = {
  works: (bbox: Bbox, day: IsoDay, signal?: AbortSignal) =>
    get<Works>(`/api/works?bbox=${bbox}&date=${day}&limit=1000`, signal),
  days: (bbox: Bbox, from: IsoDay, days: number, signal?: AbortSignal) =>
    get<DayCount[]>(`/api/days?bbox=${bbox}&from=${from}&days=${days}`, signal),
  work: (ref: string, signal?: AbortSignal) => get<WorkDetail>(`/api/works/${encodeURIComponent(ref)}`, signal),
  summary: (signal?: AbortSignal) => get<Summary>('/api/summary', signal),

  plan: (points: LonLat[], signal?: AbortSignal) => call<Plan>('POST', '/api/plans', { body: { points }, signal }),
  saveRoute: (points: LonLat[], name: string | null) =>
    call<SavedRoute & { token: string }>('POST', '/api/routes', { body: { points, name } }),
  route: (token: string, signal?: AbortSignal) => get<SavedRoute>('/api/route', signal, token),
  routeWorks: (token: string, day: IsoDay, signal?: AbortSignal) => get<Works>(`/api/route/works?date=${day}`, signal, token),
  routeDays: (token: string, from: IsoDay, days: number, signal?: AbortSignal) =>
    get<DayCount[]>(`/api/route/days?from=${from}&days=${days}`, signal, token),
  deleteRoute: (token: string) => call<void>('DELETE', '/api/route', { token }),
  /**
   * Places whose name starts with what's typed (or a full postcode), nearest `near` first. POST so what's typed and
   * where the map is (often someone's home or work) stay out of URLs and logs.
   */
  places: (query: string, near: LonLat | null, signal?: AbortSignal) =>
    call<{ places: Place[] }>('POST', '/api/places', { body: { query, near }, signal }).then((r) => r.places),
};

/** An error in words for the page: the API's own reason when it gave one. */
export const errorMessage = (e: Error) =>
  e instanceof Refused ? e.message : e instanceof NotFound ? 'Not found.' : `Something went wrong: ${e.message}`;

export const isAbort = (e: unknown) => e instanceof DOMException && e.name === 'AbortError';
