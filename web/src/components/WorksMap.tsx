import type { Feature, Geometry, LineString, Polygon, Position } from 'geojson';
import {
  AttributionControl,
  type ExpressionSpecification,
  type GeoJSONSource,
  type LngLatBoundsLike,
  Map as MapLibreMap,
  type MapLayerMouseEvent,
  Marker,
  NavigationControl,
  setWorkerUrl,
} from 'maplibre-gl';
import 'maplibre-gl/dist/maplibre-gl.css';
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { useEffect, useRef } from 'react';
import type { Bbox, LonLat, Works } from '../lib/api';
import { expoOut, reducedMotion } from '../lib/motion';
import type { PointRole } from '../lib/route';
import type { View } from '../lib/url';
import { impactColour, impactRank, impacts } from '../lib/words';

type Props = {
  works: Works | null;
  initialView: View;
  selected: string | null;
  hovered: string | null;
  /** Somewhere to bring into view: a work picked from the list, or an area with data. A new object each time. */
  focus: Focus | null;
  /** A route to draw under the works: saved, or being drawn. */
  overlay: Overlay | null;
  /** Drawing a route: clicks add points instead of picking works. */
  drawing: boolean;
  onMove: (bbox: Bbox, view: View) => void;
  onSelect: (ref: string | null) => void;
  onHover: (ref: string | null) => void;
  onAddPoint: (p: LonLat) => void;
  onMovePoint: (role: PointRole, via: number, p: LonLat) => void;
  /** How much of the map's left edge the floating panel covers, in pixels (0 on phones). */
  insetLeft: number;
};

/** A route on the map: pins for its start (A) and destination (B), dots for stops on the way. Editable ones can be dragged. */
export type Overlay = {
  line: LineString | null;
  corridor: Polygon | null;
  points: { at: LonLat; role: PointRole; via: number }[];
  editable: boolean;
};

// OpenFreeMap: free OpenStreetMap vector tiles with no key or tracking. A quiet grey basemap so the works carry the colour.
const BASEMAP = 'https://tiles.openfreemap.org/styles/positron';

// MapLibre finds its worker relative to its own file, which Vite's dependency bundling moves. Say where it is.
setWorkerUrl(workerUrl);

const colour: ExpressionSpecification = [
  'match', ['get', 'impact'],
  ...impacts.flatMap((i) => [i, impactColour[i]]),
  impactColour.Unknown,
] as unknown as ExpressionSpecification;

const rank: ExpressionSpecification = [
  'match', ['get', 'impact'],
  ...impacts.flatMap((i) => [i, impactRank[i]]),
  0,
] as unknown as ExpressionSpecification;

const isPoint: ExpressionSpecification = ['==', ['geometry-type'], 'Point'];
const isArea: ExpressionSpecification = ['in', ['geometry-type'], ['literal', ['Polygon', 'MultiPolygon']]];
const notPoint: ExpressionSpecification = ['!=', ['geometry-type'], 'Point'];
const isClosure: ExpressionSpecification = ['==', ['get', 'impact'], 'Closure'];
const state = (key: string): ExpressionSpecification => ['boolean', ['feature-state', key], false];

const SIGN_YELLOW = '#FFD100';
/** Your route: the usual map blue, well clear of the red impact ramp. */
export const ROUTE_BLUE = '#1F5BD8';

/** [[west, south], [east, north]]. `always` moves even if it's already on screen. */
export type Focus = { bounds: [[number, number], [number, number]]; always?: boolean };

export function WorksMap(props: Props) {
  const { works, initialView, selected, hovered, focus, overlay, drawing, insetLeft } = props;
  const container = useRef<HTMLDivElement>(null);
  const map = useRef<MapLibreMap | null>(null);
  const ready = useRef(false);
  const latest = useRef(props);
  latest.current = props;
  const markers = useRef<Marker[]>([]);
  const shown = useRef({ selected: null as string | null, hovered: null as string | null });
  const pinned = useRef<string[]>([]);

  // Create the map once.
  useEffect(() => {
    if (!container.current) return;
    const m = new MapLibreMap({
      container: container.current,
      style: BASEMAP,
      center: [initialView.lon, initialView.lat],
      zoom: initialView.zoom,
      minZoom: 5,
      maxZoom: 18,
      attributionControl: false,
      dragRotate: false,
      pitchWithRotate: false,
    });
    m.touchZoomRotate.disableRotation();
    m.addControl(new NavigationControl({ showCompass: false }), 'top-right');
    m.addControl(new AttributionControl({ compact: true }), 'bottom-right');
    map.current = m;
    // Development only: lets a browser test read the map's state.
    if (import.meta.env.DEV) (window as unknown as { roadwatchMap?: MapLibreMap }).roadwatchMap = m;

    // The area people can see: the floating panel covers the map's left edge, so works under it aren't "in view".
    const report = () => {
      const b = m.getBounds();
      const c = m.getCenter();
      const west = Math.max(b.getWest(), m.unproject([latest.current.insetLeft, 0]).lng);
      const bbox = [west, b.getSouth(), b.getEast(), b.getNorth()].map((n) => n.toFixed(5)).join(',');
      latest.current.onMove(bbox, { zoom: m.getZoom(), lat: c.lat, lon: c.lng });
    };

    m.on('load', () => {
      m.addSource('works', { type: 'geojson', data: { type: 'FeatureCollection', features: [] }, promoteId: 'workReference' });
      m.addSource('route', { type: 'geojson', data: { type: 'FeatureCollection', features: [] } });

      // The route under the works: its corridor (what counts as "on it"), then the line, cased in white.
      m.addLayer({ id: 'route-corridor', type: 'fill', source: 'route', filter: ['==', ['geometry-type'], 'Polygon'],
        paint: { 'fill-color': ROUTE_BLUE, 'fill-opacity': 0.08 } });
      m.addLayer({ id: 'route-casing', type: 'line', source: 'route', filter: ['==', ['geometry-type'], 'LineString'],
        layout: { 'line-cap': 'round', 'line-join': 'round' },
        paint: { 'line-color': '#FFFFFF', 'line-width': ['interpolate', ['linear'], ['zoom'], 9, 5, 15, 10] } });
      m.addLayer({ id: 'route-line', type: 'line', source: 'route', filter: ['==', ['geometry-type'], 'LineString'],
        layout: { 'line-cap': 'round', 'line-join': 'round' },
        paint: { 'line-color': ROUTE_BLUE, 'line-width': ['interpolate', ['linear'], ['zoom'], 9, 2.5, 15, 6], 'line-opacity': 0.9 } });

      // Areas: a light wash; their outlines come from the line layers below.
      m.addLayer({ id: 'works-area', type: 'fill', source: 'works', filter: isArea,
        paint: { 'fill-color': colour, 'fill-opacity': 0.28 } });

      // Selection halo under lines and areas.
      m.addLayer({ id: 'works-line-halo', type: 'line', source: 'works', filter: notPoint,
        layout: { 'line-cap': 'round', 'line-join': 'round' },
        paint: { 'line-color': SIGN_YELLOW, 'line-width': 14, 'line-opacity': ['case', state('selected'), 1, 0] } });
      m.addLayer({ id: 'works-line', type: 'line', source: 'works', filter: notPoint,
        layout: { 'line-cap': 'round', 'line-join': 'round', 'line-sort-key': rank },
        paint: { 'line-color': colour, 'line-width': ['case', state('hover'), 7, 5] } });
      // Closures wear barrier stripes: white dashes over the darkest red.
      m.addLayer({ id: 'works-line-stripe', type: 'line', source: 'works', filter: ['all', notPoint, isClosure],
        paint: { 'line-color': '#FFFFFF', 'line-width': ['case', state('hover'), 3, 2], 'line-dasharray': [1.2, 1.2] } });

      // Points: an overrun ring, the selection halo, then the dot.
      m.addLayer({ id: 'works-point-halo', type: 'circle', source: 'works', filter: isPoint,
        paint: {
          'circle-radius': ['interpolate', ['linear'], ['zoom'], 8, 9, 15, 15],
          'circle-color': SIGN_YELLOW,
          'circle-opacity': ['case', state('selected'), 1, 0],
          'circle-stroke-width': ['case', state('selected'), 1.5, 0],
          'circle-stroke-color': '#000',
        } });
      m.addLayer({ id: 'works-point', type: 'circle', source: 'works', filter: isPoint,
        layout: { 'circle-sort-key': rank },
        paint: {
          'circle-radius': ['interpolate', ['linear'], ['zoom'],
            8, ['case', isClosure, 5, 3.5],
            15, ['case', isClosure, 10, 7]],
          'circle-color': colour,
          // A dark ring keeps the light end of the ramp visible on a light map; overruns get a thick black one.
          'circle-stroke-color': ['case', ['get', 'overrunning'], '#000', isClosure, '#FFFFFF', 'rgba(0,0,0,0.55)'],
          'circle-stroke-width': ['case', ['get', 'overrunning'], 3, state('hover'), 2.5, isClosure, 2, 1],
        } });

      ready.current = true;
      report();
    });

    m.on('moveend', report);

    const layers = ['works-point', 'works-line', 'works-area'];
    const top = (e: MapLayerMouseEvent) => {
      const features = m.queryRenderedFeatures(e.point, { layers });
      // Worst first, so a closure under a footway job wins the click.
      features.sort((a, b) => impactRank[b.properties.impact as keyof typeof impactRank] - impactRank[a.properties.impact as keyof typeof impactRank]);
      return (features[0]?.properties.workReference as string | undefined) ?? null;
    };
    m.on('click', (e) => {
      if (latest.current.drawing) latest.current.onAddPoint([round6(e.lngLat.lng), round6(e.lngLat.lat)]);
      else latest.current.onSelect(top(e));
    });
    m.on('mousemove', (e) => {
      if (latest.current.drawing) return;
      const ref = top(e);
      m.getCanvas().style.cursor = ref ? 'pointer' : '';
      latest.current.onHover(ref);
    });
    m.on('mouseout', () => latest.current.onHover(null));

    return () => {
      ready.current = false;
      m.remove();
      map.current = null;
    };
    // Created once: later view changes come from the user moving the map, or from `focus`.
  }, []);

  // New data.
  useEffect(() => {
    const m = map.current;
    if (!m || !works) return;
    const apply = () => {
      (m.getSource('works') as GeoJSONSource | undefined)?.setData(works);
      // Feature state outlives setData. Clear it all and set the current selection and hover again, or a work
      // highlighted under the old data stays highlighted when another is chosen.
      m.removeFeatureState({ source: 'works' });
      const { selected: sel, hovered: hov } = latest.current;
      if (sel) m.setFeatureState({ source: 'works', id: sel }, { selected: true });
      if (hov) m.setFeatureState({ source: 'works', id: hov }, { hover: true });
      shown.current = { selected: sel, hovered: hov };
    };
    if (ready.current) apply(); else m.once('load', apply);
  }, [works]);

  // The route overlay: corridor and line as data, points as numbered markers (draggable while drawing).
  useEffect(() => {
    const m = map.current;
    if (!m) return;
    const apply = () => {
      const features: Feature[] = [];
      if (overlay?.corridor) features.push({ type: 'Feature', properties: {}, geometry: overlay.corridor });
      if (overlay?.line) features.push({ type: 'Feature', properties: {}, geometry: overlay.line });
      (m.getSource('route') as GeoJSONSource | undefined)?.setData({ type: 'FeatureCollection', features });
    };
    if (ready.current) apply(); else m.once('load', apply);

    markers.current.forEach((mk) => mk.remove());
    const points = overlay?.points ?? [];
    // Pins that weren't there before drop in; the rest are redrawn where they were, without moving.
    const before = new Set(pinned.current);
    pinned.current = points.map((p) => `${p.role}:${p.at.join(',')}`);
    markers.current = points.map((p, i) => {
      const el = document.createElement('div');
      el.className = `waypoint is-${p.role}`;
      el.setAttribute('aria-hidden', 'true');
      const face = document.createElement('span');
      face.className = `waypoint__face${before.has(pinned.current[i]!) ? '' : ' is-new'}`;
      if (p.role !== 'via') {
        const letter = document.createElement('span');
        letter.className = 'waypoint__letter';
        letter.textContent = p.role === 'start' ? 'A' : 'B';
        face.append(letter);
      }
      el.append(face);
      const mk = new Marker({ element: el, draggable: overlay?.editable ?? false, anchor: p.role === 'via' ? 'center' : 'bottom' })
        .setLngLat(p.at).addTo(m);
      mk.on('dragend', () => {
        const at = mk.getLngLat();
        latest.current.onMovePoint(p.role, p.via, [round6(at.lng), round6(at.lat)]);
      });
      return mk;
    });
  }, [overlay]);

  useEffect(() => {
    if (map.current) map.current.getCanvas().style.cursor = drawing ? 'crosshair' : '';
  }, [drawing]);

  // Selection and hover as feature state, so restyling needs no new data.
  useEffect(() => {
    const m = map.current;
    if (!m || !ready.current) return;
    const set = (key: 'selected' | 'hovered', stateKey: string, ref: string | null) => {
      const prev = shown.current[key];
      if (prev && prev !== ref) m.setFeatureState({ source: 'works', id: prev }, { [stateKey]: false });
      if (ref) m.setFeatureState({ source: 'works', id: ref }, { [stateKey]: true });
      shown.current[key] = ref;
    };
    set('selected', 'selected', selected);
    set('hovered', 'hover', hovered);
  }, [selected, hovered, works]);

  // Bring something into view, without moving if it's already comfortably on screen.
  useEffect(() => {
    const m = map.current;
    if (!m || !focus) return;
    const [[w, s], [e, n]] = focus.bounds;
    const view = m.getBounds();
    const visibleWest = m.unproject([insetLeft, 0]).lng;
    if (!focus.always && w > visibleWest && view.contains([w, s]) && view.contains([e, n]) && m.getZoom() >= 13) return;
    const point = w === e && s === n;
    m.fitBounds(focus.bounds as LngLatBoundsLike, {
      // More at the top: a route pin stands above its point, and the planner's hint sits over the top of the map.
      padding: { top: 112, right: 64, bottom: 64, left: 64 },
      maxZoom: point ? 14 : 16,
      duration: reducedMotion() ? 0 : 900,
      easing: expoOut,
    });
  }, [focus]);

  // Keep the camera's centre in the part of the map the panel doesn't cover.
  useEffect(() => {
    const m = map.current;
    if (!m) return;
    m.setPadding({ left: insetLeft, top: 0, right: 0, bottom: 0 });
    if (ready.current) m.fire('moveend'); // the visible area changed: report it again
  }, [insetLeft]);

  return <div ref={container} className="map" role="region" aria-label="Map of works. The list beside it has the same works." />;
}

const round6 = (n: number) => Math.round(n * 1e6) / 1e6;

export function boundsOf(g: Geometry): Focus['bounds'] | null {
  const pts: Position[] = [];
  const walk = (c: unknown): void => {
    if (Array.isArray(c) && typeof c[0] === 'number') pts.push(c as Position);
    else if (Array.isArray(c)) c.forEach(walk);
  };
  if (g.type === 'GeometryCollection') g.geometries.forEach((x) => walk('coordinates' in x ? x.coordinates : []));
  else walk(g.coordinates);
  if (pts.length === 0) return null;
  const xs = pts.map((p) => p[0]!);
  const ys = pts.map((p) => p[1]!);
  return [[Math.min(...xs), Math.min(...ys)], [Math.max(...xs), Math.max(...ys)]];
}
