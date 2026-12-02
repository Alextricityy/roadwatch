import type { Geometry, Position } from 'geojson';
import {
  AttributionControl,
  type ExpressionSpecification,
  type GeoJSONSource,
  type LngLatBoundsLike,
  Map as MapLibreMap,
  type MapLayerMouseEvent,
  NavigationControl,
  setWorkerUrl,
} from 'maplibre-gl';
import 'maplibre-gl/dist/maplibre-gl.css';
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import { useEffect, useRef } from 'react';
import type { Bbox, Works } from '../lib/api';
import type { View } from '../lib/url';
import { impactColour, impactRank, impacts } from '../lib/words';

type Props = {
  works: Works | null;
  initialView: View;
  selected: string | null;
  hovered: string | null;
  /** Somewhere to bring into view: a work picked from the list, or an area with data. A new object each time. */
  focus: Focus | null;
  onMove: (bbox: Bbox, view: View) => void;
  onSelect: (ref: string | null) => void;
  onHover: (ref: string | null) => void;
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

/** [[west, south], [east, north]]. `always` moves even if it's already on screen. */
export type Focus = { bounds: [[number, number], [number, number]]; always?: boolean };

export function WorksMap({ works, initialView, selected, hovered, focus, onMove, onSelect, onHover }: Props) {
  const container = useRef<HTMLDivElement>(null);
  const map = useRef<MapLibreMap | null>(null);
  const ready = useRef(false);
  const latest = useRef({ onMove, onSelect, onHover });
  latest.current = { onMove, onSelect, onHover };
  const shown = useRef({ selected: null as string | null, hovered: null as string | null });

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

    const report = () => {
      const b = m.getBounds();
      const c = m.getCenter();
      const bbox = [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map((n) => n.toFixed(5)).join(',');
      latest.current.onMove(bbox, { zoom: m.getZoom(), lat: c.lat, lon: c.lng });
    };

    m.on('load', () => {
      m.addSource('works', { type: 'geojson', data: { type: 'FeatureCollection', features: [] }, promoteId: 'workReference' });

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
    m.on('click', (e) => latest.current.onSelect(top(e)));
    m.on('mousemove', (e) => {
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
      shown.current = { selected: null, hovered: null }; // setData clears feature state
    };
    if (ready.current) apply(); else m.once('load', apply);
  }, [works]);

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
    if (!focus.always && view.contains([w, s]) && view.contains([e, n]) && m.getZoom() >= 13) return;
    const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
    m.fitBounds(focus.bounds as LngLatBoundsLike, { padding: 64, maxZoom: 16, duration: reduce ? 0 : 600 });
  }, [focus]);

  return <div ref={container} className="map" role="region" aria-label="Map of works. The list beside it has the same works." />;
}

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
