import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { DayStrip } from './components/DayStrip';
import { Legend } from './components/Legend';
import { RouteDraw } from './components/RouteDraw';
import { RouteHeader } from './components/RouteHeader';
import { WorkDetail } from './components/WorkDetail';
import { WorkList } from './components/WorkList';
import { boundsOf, type Focus, type Overlay, WorksMap } from './components/WorksMap';
import { api, type Authority, type Bbox, isAbort, type LonLat, NotFound, type Plan, Refused } from './lib/api';
import { addDays, daysBetween, type IsoDay, longDate, mondayOf, shortDateYear, ukClock, ukDayOf, ukToday } from './lib/dates';
import { forgetRoute, loadMyRoutes, type MyRoute, rememberRoute } from './lib/myRoutes';
import { formatUrl, parseUrl, type View } from './lib/url';
import { useLoad } from './lib/useLoad';
import { affectsTraffic, type Impact, impacts, titleCase } from './lib/words';

/** All of England, until we know where there's data. */
const ENGLAND: View = { zoom: 5.6, lat: 52.8, lon: -1.6 };
const STRIP_DAYS = 14;
const MAX_POINTS = 20;

const stripStartFor = (day: IsoDay) => addDays(mondayOf(day), -7);

const message = (e: Error | null) =>
  !e ? null : e instanceof Refused ? e.message : e instanceof NotFound ? 'Not found.' : `Something went wrong: ${e.message}`;

export function App() {
  const initial = useMemo(() => parseUrl(location.search, location.hash), []);
  const today = useMemo(() => ukToday(), []);

  const [day, setDay] = useState<IsoDay>(initial.day ?? today);
  const [stripStart, setStripStart] = useState(() => stripStartFor(initial.day ?? today));
  const [view, setView] = useState<View>(initial.view ?? ENGLAND);
  const [bbox, setBbox] = useState<Bbox | null>(null);
  const [selected, setSelected] = useState<string | null>(initial.work);
  const [hovered, setHovered] = useState<string | null>(null);
  const [focus, setFocus] = useState<Focus | null>(null);
  const [showOffRoad, setShowOffRoad] = useState(false);

  // Routes: one open by its secret token, or one being drawn.
  const [routeToken, setRouteToken] = useState<string | null>(initial.route);
  const [justSaved, setJustSaved] = useState(false);
  const [flash, setFlash] = useState<string | null>(null);
  const [myRoutes, setMyRoutes] = useState<MyRoute[]>(() => loadMyRoutes());
  const [drawing, setDrawing] = useState(false);
  const [draft, setDraft] = useState<LonLat[]>([]);
  const [plan, setPlan] = useState<Plan | null>(null);
  const [planning, setPlanning] = useState(false);
  const [planError, setPlanError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);

  const summary = useLoad((s) => api.summary(s), []);
  const route = useLoad(routeToken ? (s) => api.route(routeToken, s) : null, [routeToken]);
  const works = useLoad(
    routeToken ? (s) => api.routeWorks(routeToken, day, s) : bbox ? (s) => api.works(bbox, day, s) : null,
    [routeToken, routeToken ? null : bbox, day],
    { keepPrevious: true },
  );
  const counts = useLoad(
    routeToken ? (s) => api.routeDays(routeToken, stripStart, STRIP_DAYS, s) : bbox ? (s) => api.days(bbox, stripStart, STRIP_DAYS, s) : null,
    [routeToken, routeToken ? null : bbox, stripStart],
    { keepPrevious: true },
  );
  const detail = useLoad(selected ? (s) => api.work(selected, s) : null, [selected]);

  // Open where the data is, unless the link said where to look (a route fits itself, below).
  const placed = useRef(initial.view !== null || initial.route !== null);
  useEffect(() => {
    if (placed.current || !summary.data) return;
    const first = summary.data.authorities.find((a) => a.bounds);
    if (first?.bounds && !initial.work) setFocus({ bounds: toFocus(first), always: true });
    placed.current = true;
  }, [summary.data, initial.work]);

  // A route brings itself into view when it opens.
  const fitted = useRef<string | null>(null);
  useEffect(() => {
    if (!routeToken || !route.data || fitted.current === routeToken) return;
    fitted.current = routeToken;
    const b = boundsOf(route.data.corridor);
    if (b) setFocus({ bounds: b, always: true });
  }, [routeToken, route.data]);

  // A shared link to a work: bring it into view once its details arrive.
  const linkedWork = useRef(initial.work);
  useEffect(() => {
    const d = detail.data;
    if (!d || d.properties.workReference !== linkedWork.current) return;
    linkedWork.current = null;
    const b = boundsOf(d.geometry);
    if (b && !initial.view && !initial.route) setFocus({ bounds: b, always: true });
  }, [detail.data, initial.view, initial.route]);

  // Keep the URL in step so any view can be shared. Today is the default, so it's left out.
  useEffect(() => {
    history.replaceState(null, '', formatUrl({ day: day === today ? null : day, work: selected, route: routeToken, view }) || location.pathname);
  }, [day, selected, view, today, routeToken]);

  // A route link followed from inside the page (or typed into the address bar) opens that route.
  useEffect(() => {
    const onHash = () => {
      const r = parseUrl(location.search, location.hash).route;
      if (r !== routeToken) openRoute(r);
    };
    addEventListener('hashchange', onHash);
    return () => removeEventListener('hashchange', onHash);
  });

  // Escape closes a work.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') setSelected(null); };
    addEventListener('keydown', onKey);
    return () => removeEventListener('keydown', onKey);
  }, []);

  // Plan the drawn route as it changes (briefly debounced; a newer plan cancels an older one).
  useEffect(() => {
    if (!drawing || draft.length < 2) {
      setPlan(null);
      setPlanError(null);
      setPlanning(false);
      return;
    }
    const controller = new AbortController();
    setPlanning(true);
    const timer = setTimeout(() => {
      api.plan(draft, controller.signal).then(
        (p) => { setPlan(p); setPlanError(null); setPlanning(false); },
        (e: unknown) => {
          if (isAbort(e)) return;
          setPlan(null);
          setPlanError(message(e as Error));
          setPlanning(false);
        },
      );
    }, 250);
    return () => { clearTimeout(timer); controller.abort(); };
  }, [drawing, draft]);

  const onMove = useCallback((b: Bbox, v: View) => { setBbox(b); setView(v); }, []);

  function openRoute(token: string | null) {
    setRouteToken(token);
    setSelected(null);
    setJustSaved(false);
    setDrawing(false);
    setFlash(null);
  }

  function startDrawing() {
    openRoute(null);
    setDraft([]);
    setSaveError(null);
    setDrawing(true);
  }

  async function saveRoute(name: string | null) {
    setSaving(true);
    setSaveError(null);
    try {
      const saved = await api.saveRoute(draft, name);
      setMyRoutes(rememberRoute({ token: saved.token, name: saved.name, savedAt: new Date().toISOString() }));
      openRoute(saved.token);
      setJustSaved(true);
      setDraft([]);
    } catch (e) {
      setSaveError(message(e as Error));
    } finally {
      setSaving(false);
    }
  }

  function onRouteDeleted() {
    if (routeToken) setMyRoutes(forgetRoute(routeToken));
    openRoute(null);
    setFlash('Route deleted.');
  }

  const shownImpacts = useMemo<readonly Impact[]>(() => (showOffRoad ? impacts : impacts.filter(affectsTraffic)), [showOffRoad]);
  const all = works.data?.features ?? [];
  // Filter the list; the map shows the same, plus the chosen work even if it's filtered out (off the road that day).
  const listed = useMemo(() => {
    const f = works.data?.features.filter((x) => shownImpacts.includes(x.properties.impact)) ?? [];
    // On a route, in journey order.
    return routeToken ? [...f].sort((a, b) => (a.properties.alongM ?? 0) - (b.properties.alongM ?? 0)) : f;
  }, [works.data, shownImpacts, routeToken]);
  const shown = useMemo(
    () => works.data && {
      ...works.data,
      features: works.data.features.filter((f) => shownImpacts.includes(f.properties.impact) || f.properties.workReference === selected),
    },
    [works.data, shownImpacts, selected],
  );
  const list = listed.map((f) => f.properties);
  const offRoadCount = all.length - list.length;

  const overlay = useMemo<Overlay | null>(() => {
    if (drawing) return { line: plan?.line ?? null, corridor: null, points: draft, editable: true };
    if (routeToken && route.data) return { line: route.data.line, corridor: route.data.corridor, points: route.data.waypoints, editable: false };
    return null;
  }, [drawing, plan, draft, routeToken, route.data]);

  const selectFromList = (ref: string) => {
    setSelected(ref);
    const f = all.find((x) => x.properties.workReference === ref);
    const b = f && boundsOf(f.geometry);
    if (b) setFocus({ bounds: b });
  };

  const pickDay = (d: IsoDay) => {
    setDay(d);
    const offset = daysBetween(stripStart, d);
    if (offset < 0 || offset >= STRIP_DAYS) setStripStart(stripStartFor(d));
  };

  const latest = summary.data?.latestEvent ?? null;
  const dataDay = latest ? ukDayOf(latest) : null;
  const authorities = summary.data?.authorities ?? [];
  const demo = summary.data?.demoRoute ?? null;
  const inView = bbox ? authorities.filter((a) => a.bounds && overlaps(a, bbox)) : [];
  const onRoute = routeToken !== null;

  return (
    <div className="app">
      <aside className="panel">
        <header className="masthead">
          <h1 className="plate">Roadwatch</h1>
          <p className="tagline">Roadworks in England, day by day</p>
        </header>

        {drawing ? (
          <RouteDraw
            points={draft}
            plan={plan}
            planning={planning}
            planError={planError}
            saving={saving}
            saveError={saveError}
            onRemovePoint={(i) => setDraft((d) => d.filter((_, j) => j !== i))}
            onClear={() => setDraft([])}
            onSave={saveRoute}
            onCancel={() => { setDrawing(false); setDraft([]); }}
          />
        ) : (
          <>
            {onRoute ? (
              <RouteHeader
                token={routeToken}
                route={route.data}
                error={route.error instanceof NotFound ? "This route doesn't exist. It may have been deleted, or the link is incomplete." : message(route.error)}
                justSaved={justSaved}
                onClose={() => openRoute(null)}
                onDeleted={onRouteDeleted}
              />
            ) : (
              <nav className="routes" aria-label="Routes">
                <button type="button" className="btn btn--primary" onClick={startDrawing}>Draw your route</button>
                {demo && (
                  <a href={`#route=${demo.token}`} onClick={(e) => { e.preventDefault(); openRoute(demo.token); }}>
                    See the demo route
                  </a>
                )}
                {myRoutes.length > 0 && (
                  <div className="routes__mine">
                    <span className="muted">Saved in this browser:</span>
                    <ul>
                      {myRoutes.map((r) => (
                        <li key={r.token}>
                          <a href={`#route=${r.token}`} onClick={(e) => { e.preventDefault(); openRoute(r.token); }}>
                            {r.name ?? `Route saved ${shortDateYear(ukDayOf(r.savedAt))}`}
                          </a>
                        </li>
                      ))}
                    </ul>
                  </div>
                )}
                {flash && <p className="notice" role="status">{flash}</p>}
              </nav>
            )}

            {!(onRoute && route.error) && (
              <DayStrip
                from={stripStart}
                length={STRIP_DAYS}
                counts={counts.data}
                selected={day}
                today={today}
                shownImpacts={shownImpacts}
                onSelect={pickDay}
                onShift={(weeks) => setStripStart((s) => addDays(s, weeks * 7))}
              />
            )}

            {selected ? (
              <WorkDetail
                summary={all.find((f) => f.properties.workReference === selected)?.properties ?? null}
                detail={detail.data}
                error={detail.error ? (detail.error instanceof NotFound ? 'This work is no longer in the data.' : `Couldn't load this work: ${detail.error.message}`) : null}
                day={day}
                onBack={() => setSelected(null)}
              />
            ) : !(onRoute && route.error) && (
              <section className="list" aria-labelledby="list-h" aria-busy={works.loading}>
                <div className="list__head">
                  <h2 id="list-h">{longDate(day)}</h2>
                  <p className="list__count" aria-live="polite">
                    {(!onRoute && !bbox) || (works.loading && !works.data)
                      ? 'Loading…'
                      : `${list.length} ${list.length === 1 ? 'job' : 'jobs'} ${onRoute ? 'on your route' : 'on the road in this area'}`}
                  </p>
                  {(offRoadCount > 0 || showOffRoad) && (
                    <label className="check">
                      <input type="checkbox" checked={showOffRoad} onChange={(e) => setShowOffRoad(e.target.checked)} />
                      Include off-road jobs{!showOffRoad && ` (${offRoadCount})`}
                    </label>
                  )}
                  {dataDay && day > dataDay && (
                    <p className="hint">Shows the plans as of {shortDateYear(dataDay)}. Changes after that aren't loaded.</p>
                  )}
                </div>

                {works.error && (
                  <div className="notice" role="alert">
                    <p>Couldn't load the works: {works.error.message}</p>
                    <button type="button" className="btn" onClick={works.retry}>Try again</button>
                  </div>
                )}

                {!works.error && works.data && list.length === 0 && (
                  <div className="empty">
                    {onRoute ? (
                      <p>Nothing on your route on {longDate(day)}. Pick another day to check.</p>
                    ) : inView.length === 0 && authorities.length > 0 ? (
                      <>
                        <p>There's no data for this area yet. Roadwatch has data for {authorities.map((a) => titleCase(a.name)).join(', ')}.</p>
                        {authorities.filter((a) => a.bounds).slice(0, 3).map((a) => (
                          <button key={a.swaCode} type="button" className="btn" onClick={() => setFocus({ bounds: toFocus(a), always: true })}>
                            Show {titleCase(a.name)}
                          </button>
                        ))}
                      </>
                    ) : (
                      <p>No jobs on the road here on {longDate(day)}. Try another day, or move the map.</p>
                    )}
                  </div>
                )}

                <WorkList works={list} hovered={hovered} onHover={setHovered} onSelect={selectFromList} />
              </section>
            )}
          </>
        )}

        <footer className="panel__foot">
          {latest && <p>Data to {shortDateYear(ukDayOf(latest))}, {ukClock(latest)}.</p>}
          <p>
            Contains public sector information licensed under the{' '}
            <a href="https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/">Open Government Licence v3.0</a>,
            from the Department for Transport's Street Manager. Contains OS data © Crown copyright and database right 2026.
          </p>
        </footer>
      </aside>

      <main className="mapwrap">
        <WorksMap
          works={shown}
          initialView={initial.view ?? ENGLAND}
          selected={selected}
          hovered={hovered}
          focus={focus}
          overlay={overlay}
          drawing={drawing}
          onMove={onMove}
          onSelect={setSelected}
          onHover={setHovered}
          onAddPoint={(p) => setDraft((d) => (d.length >= MAX_POINTS ? d : [...d, p]))}
          onMovePoint={(i, p) => setDraft((d) => d.map((q, j) => (j === i ? p : q)))}
        />
        {drawing && <p className="map-hint" aria-hidden="true">{draft.length === 0 ? 'Click where you start' : draft.length === 1 ? 'Click where you finish' : 'Click to add a point at the end'}</p>}
        <Legend impacts={shownImpacts} route={overlay !== null} />
      </main>
    </div>
  );
}

const toFocus = (a: Authority): Focus['bounds'] => [[a.bounds!.minLon, a.bounds!.minLat], [a.bounds!.maxLon, a.bounds!.maxLat]];

function overlaps(a: Authority, bbox: Bbox): boolean {
  const [w, s, e, n] = bbox.split(',').map(Number) as [number, number, number, number];
  const b = a.bounds!;
  return b.minLon <= e && b.maxLon >= w && b.minLat <= n && b.maxLat >= s;
}
