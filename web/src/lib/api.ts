import type { Feature, FeatureCollection, Geometry } from 'geojson';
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
export type Summary = { events: number; works: number; latestEvent: string | null; authorities: Authority[] };

/** minLon,minLat,maxLon,maxLat in WGS84. */
export type Bbox = string;

export class NotFound extends Error {}

async function get<T>(path: string, signal?: AbortSignal): Promise<T> {
  const res = await fetch(path, { signal, headers: { accept: 'application/json, application/geo+json' } });
  if (res.status === 404) throw new NotFound(path);
  if (!res.ok) throw new Error(`${res.status} ${res.statusText} from ${path}`);
  return (await res.json()) as T;
}

export const api = {
  works: (bbox: Bbox, day: IsoDay, signal?: AbortSignal) =>
    get<Works>(`/api/works?bbox=${bbox}&date=${day}&limit=1000`, signal),
  days: (bbox: Bbox, from: IsoDay, days: number, signal?: AbortSignal) =>
    get<DayCount[]>(`/api/days?bbox=${bbox}&from=${from}&days=${days}`, signal),
  work: (ref: string, signal?: AbortSignal) => get<WorkDetail>(`/api/works/${encodeURIComponent(ref)}`, signal),
  summary: (signal?: AbortSignal) => get<Summary>('/api/summary', signal),
};

export const isAbort = (e: unknown) => e instanceof DOMException && e.name === 'AbortError';
