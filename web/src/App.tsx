import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { DayStrip } from './components/DayStrip';
import { Legend } from './components/Legend';
import { RouteHeader } from './components/RouteHeader';
import { RoutePlanner } from './components/RoutePlanner';
import { WorkDetail } from './components/WorkDetail';
import { WorkList } from './components/WorkList';
import { boundsOf, type Focus, type Overlay, WorksMap } from './components/WorksMap';
import { RouteList, RoutesMenu } from './components/YourRoutes';
import { api, type Authority, type Bbox, errorMessage, type LonLat, NotFound } from './lib/api';
import { addDays, daysBetween, type IsoDay, longDate, mondayOf, shortDateYear, ukClock, ukDayOf, ukToday } from './lib/dates';
import { swapView } from './lib/motion';
import { forgetRoute, loadMyRoutes, type MyRoute, rememberRoute } from './lib/myRoutes';
import { rolesOf } from './lib/route';
import { formatUrl, parseUrl, type View } from './lib/url';
import { useLoad } from './lib/useLoad';
import { useRouteDraft } from './lib/useRouteDraft';
import { affectsTraffic, type Impact, impacts, titleCase } from './lib/words';

/** All of England, until we know where there's data. */
const ENGLAND: View = { zoom: 5.6, lat: 52.8, lon: -1.6 };
const STRIP_DAYS = 14;

const stripStartFor = (day: IsoDay) => addDays(mondayOf(day), -7);

const message = (e: Error | null) => (e ? errorMessage(e) : null);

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

  // The panel floats over the map on wide screens: tell the map how much of it the panel covers.
  const sheet = useRef<HTMLElement>(null);
  const [insetLeft, setInsetLeft] = useState(0);
  useEffect(() => {
    const el = sheet.current;
    if (!el) return;
    const wide = matchMedia('(min-width: 761px)');
    const measure = () => setInsetLeft(wide.matches ? Math.round(el.getBoundingClientRect().right) : 0);
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    wide.addEventListener('change', measure);
    return () => { ro.disconnect(); wide.removeEventListener('change', measure); };
  }, []);

  const summary = useLoad((s) => api.summary(s), []);
  const rules = summary.data?.routeRules ?? null;
  const draft = useRouteDraft(rules?.maxPoints);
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

  // A route being planned comes into view once both ends are known, unless it's on screen already. Stops added on
  // the way don't move the map.
  const fittedEnds = useRef<string | null>(null);
  useEffect(() => {
    if (!draft.plan || !draft.start || !draft.end) return;
    const ends = `${draft.start.at.join()}|${draft.end.at.join()}`;
    if (fittedEnds.current === ends) return;
    fittedEnds.current = ends;
    const b = boundsOf(draft.plan.line);
    if (b) setFocus({ bounds: b });
  }, [draft.plan, draft.start, draft.end]);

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
  const open = useRef(selected);
  open.current = selected;
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && open.current) swapView('back', () => setSelected(null)); };
    addEventListener('keydown', onKey);
    return () => removeEventListener('keydown', onKey);
  }, []);

  const onMove = useCallback((b: Bbox, v: View) => { setBbox(b); setView(v); }, []);
  // Searches for a place look near the middle of the map, as it is when the search runs.
  const viewNow = useRef(view);
  viewNow.current = view;
  const near = useCallback((): LonLat => [viewNow.current.lon, viewNow.current.lat], []);

  // Changing what the panel shows is a view transition: forward into a route, a work or the planner, back out.
  function openRoute(token: string | null) {
    swapView(token ? 'forward' : 'back', () => {
      setRouteToken(token);
      setSelected(null);
      setJustSaved(false);
      draft.stop();
      setFlash(null);
    });
  }

  function startDrawing() {
    swapView('forward', () => {
      setRouteToken(null);
      setSelected(null);
      setJustSaved(false);
      setFlash(null);
      draft.begin();
    });
  }

  // Also the map's click handler: a click on empty map with nothing open changes nothing, so no transition.
  const select = (ref: string | null) => {
    if (ref === open.current) return;
    swapView(ref ? 'forward' : 'back', () => setSelected(ref));
  };

  function forget(token: string) {
    setMyRoutes(forgetRoute(token));
  }

  const showPoint = useCallback((at: LonLat) => setFocus({ bounds: [at, at], always: true }), []);

  async function saveRoute(name: string | null) {
    const saved = await draft.save(name);
    if (!saved) return;
    setMyRoutes(rememberRoute({ token: saved.token, name: saved.name, savedAt: new Date().toISOString() }));
    openRoute(saved.token);
    setJustSaved(true);
  }

  function onRouteDeleted() {
    if (routeToken) setMyRoutes(forgetRoute(routeToken));
    openRoute(null);
    setFlash('Route deleted.');
  }

  function cancelDrawing() {
    swapView('back', () => draft.stop());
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
    if (draft.drawing) {
      const points: Overlay['points'] = [
        ...(draft.start ? [{ at: draft.start.at, role: 'start' as const, via: -1 }] : []),
        ...draft.via.map((at, i) => ({ at, role: 'via' as const, via: i })),
        ...(draft.end ? [{ at: draft.end.at, role: 'end' as const, via: -1 }] : []),
      ];
      return { line: draft.plan?.line ?? null, corridor: null, points, editable: true };
    }
    if (routeToken && route.data) return { line: route.data.line, corridor: route.data.corridor, points: rolesOf(route.data.waypoints), editable: false };
    return null;
  }, [draft.drawing, draft.plan, draft.start, draft.via, draft.end, routeToken, route.data]);

  const selectFromList = (ref: string) => {
    select(ref);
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

  const listKey = `${day}|${routeToken ?? ''}`;
  const pointsHint = !draft.start ? 'Click where you start' : !draft.end ? "Click where you're going" : 'Click to add a stop on the way';

  return (
    <div className="app">
      <aside className="sheet" ref={sheet}>
        <header className="masthead">
          <h1 className="plate">Roadwatch</h1>
          <RoutesMenu routes={myRoutes} demo={demo} current={routeToken} onOpen={openRoute} onForget={forget} onPlan={startDrawing} />
        </header>

        <div className="sheet__body">
          {draft.drawing ? (
            <RoutePlanner draft={draft} rules={rules} onSave={saveRoute} onCancel={cancelDrawing} onFound={showPoint} near={near} />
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
              ) : !selected && (
                <section className="home" aria-labelledby="home-h">
                  <h2 id="home-h" className="home__title">Roadworks in England, day by day</h2>
                  <button type="button" className="btn btn--primary btn--block" onClick={startDrawing}><span>Plan a route</span></button>
                  {flash && <p className="notice" role="status">{flash}</p>}
                  {(myRoutes.length > 0 || demo) && (
                    <nav className="home__routes" aria-labelledby="yours-h">
                      <h3 id="yours-h">{myRoutes.length > 0 ? 'Your routes' : 'Try the demo'}</h3>
                      <RouteList routes={myRoutes} demo={demo} current={routeToken} onOpen={openRoute} onForget={forget} />
                      {myRoutes.length > 0 && <p className="hint">Kept in this browser only. Removing one here doesn't delete it: open it and choose Delete route for that.</p>}
                    </nav>
                  )}
                </section>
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
                  onBack={() => select(null)}
                />
              ) : !(onRoute && route.error) && (
                <section className="list" aria-labelledby="list-h" aria-busy={works.loading}>
                  <div className="list__head">
                    <h2 id="list-h">{longDate(day)}</h2>
                    <p className="list__count" aria-live="polite">
                      {(!onRoute && !bbox) || (works.loading && !works.data)
                        ? 'Loading…'
                        : `${list.length} ${list.length === 1 ? 'job' : 'jobs'} ${onRoute ? 'on your route' : 'on the road in view'}`}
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
                      <button type="button" className="btn" onClick={works.retry}><span>Try again</span></button>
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
                              <span>Show {titleCase(a.name)}</span>
                            </button>
                          ))}
                        </>
                      ) : (
                        <p>No jobs on the road here on {longDate(day)}. Try another day, or move the map.</p>
                      )}
                    </div>
                  )}

                  <WorkList works={list} listKey={listKey} hovered={hovered} onHover={setHovered} onSelect={selectFromList} />
                </section>
              )}
            </>
          )}
          <footer className="sheet__foot">
            {latest && <p>Data to {shortDateYear(ukDayOf(latest))}, {ukClock(latest)}.</p>}
            <p>
              Contains public sector information licensed under the{' '}
              <a href="https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/">Open Government Licence v3.0</a>,
              from the Department for Transport's Street Manager. Contains OS data © Crown copyright and database right 2026.
              Contains Royal Mail data © Royal Mail copyright and database right 2026. Contains National Statistics data ©
              Crown copyright and database right 2026. Places from{' '}
              <a href="https://www.openstreetmap.org/copyright">© OpenStreetMap contributors</a>, under the Open Database Licence.
            </p>
          </footer>
        </div>
      </aside>

      <main className="mapwrap">
        <WorksMap
          works={shown}
          initialView={initial.view ?? ENGLAND}
          selected={selected}
          hovered={hovered}
          focus={focus}
          overlay={overlay}
          drawing={draft.drawing}
          insetLeft={insetLeft}
          onMove={onMove}
          onSelect={select}
          onHover={setHovered}
          onAddPoint={draft.addPoint}
          onMovePoint={draft.movePoint}
        />
        {draft.drawing && !draft.full && <p key={pointsHint} className="map-hint" aria-hidden="true">{pointsHint}</p>}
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
