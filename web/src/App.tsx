import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { DayStrip } from './components/DayStrip';
import { Legend } from './components/Legend';
import { WorkDetail } from './components/WorkDetail';
import { WorkList } from './components/WorkList';
import { boundsOf, type Focus, WorksMap } from './components/WorksMap';
import { api, type Authority, type Bbox, NotFound } from './lib/api';
import { addDays, daysBetween, type IsoDay, longDate, mondayOf, shortDateYear, ukClock, ukDayOf, ukToday } from './lib/dates';
import { formatUrl, parseUrl, type View } from './lib/url';
import { useLoad } from './lib/useLoad';
import { affectsTraffic, type Impact, impacts, titleCase } from './lib/words';

/** All of England, until we know where there's data. */
const ENGLAND: View = { zoom: 5.6, lat: 52.8, lon: -1.6 };
const STRIP_DAYS = 14;

const stripStartFor = (day: IsoDay) => addDays(mondayOf(day), -7);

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

  const summary = useLoad((s) => api.summary(s), []);
  const works = useLoad(bbox ? (s) => api.works(bbox, day, s) : null, [bbox, day], { keepPrevious: true });
  const counts = useLoad(bbox ? (s) => api.days(bbox, stripStart, STRIP_DAYS, s) : null, [bbox, stripStart], { keepPrevious: true });
  const detail = useLoad(selected ? (s) => api.work(selected, s) : null, [selected]);

  // Open where the data is, unless the link said where to look.
  const placed = useRef(initial.view !== null);
  useEffect(() => {
    if (placed.current || !summary.data) return;
    const first = summary.data.authorities.find((a) => a.bounds);
    if (first?.bounds && !initial.work) setFocus({ bounds: toFocus(first), always: true });
    placed.current = true;
  }, [summary.data, initial.work]);

  // A shared link to a work: bring it into view once its details arrive.
  const linkedWork = useRef(initial.work);
  useEffect(() => {
    const d = detail.data;
    if (!d || d.properties.workReference !== linkedWork.current) return;
    linkedWork.current = null;
    const b = boundsOf(d.geometry);
    if (b && !initial.view) setFocus({ bounds: b, always: true });
  }, [detail.data, initial.view]);

  // Keep the URL in step so any view can be shared. Today is the default, so it's left out.
  useEffect(() => {
    history.replaceState(null, '', formatUrl({ day: day === today ? null : day, work: selected, view }) || location.pathname);
  }, [day, selected, view, today]);

  // Escape closes a work.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') setSelected(null); };
    addEventListener('keydown', onKey);
    return () => removeEventListener('keydown', onKey);
  }, []);

  const onMove = useCallback((b: Bbox, v: View) => { setBbox(b); setView(v); }, []);

  const shownImpacts = useMemo<readonly Impact[]>(() => (showOffRoad ? impacts : impacts.filter(affectsTraffic)), [showOffRoad]);
  const all = works.data?.features ?? [];
  // Filter the list; the map shows the same, plus the chosen work even if it's filtered out (off the road that day).
  const listed = useMemo(
    () => works.data?.features.filter((f) => shownImpacts.includes(f.properties.impact)) ?? [],
    [works.data, shownImpacts],
  );
  const shown = useMemo(
    () => works.data && {
      ...works.data,
      features: works.data.features.filter((f) => shownImpacts.includes(f.properties.impact) || f.properties.workReference === selected),
    },
    [works.data, shownImpacts, selected],
  );
  const list = listed.map((f) => f.properties);
  const offRoadCount = all.length - list.length;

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
  const inView = bbox ? authorities.filter((a) => a.bounds && overlaps(a, bbox)) : [];

  return (
    <div className="app">
      <aside className="panel">
        <header className="masthead">
          <h1 className="plate">Roadwatch</h1>
          <p className="tagline">Roadworks in England, day by day</p>
        </header>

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

        {selected ? (
          <WorkDetail
            summary={all.find((f) => f.properties.workReference === selected)?.properties ?? null}
            detail={detail.data}
            error={detail.error ? (detail.error instanceof NotFound ? 'This work is no longer in the data.' : `Couldn't load this work: ${detail.error.message}`) : null}
            day={day}
            onBack={() => setSelected(null)}
          />
        ) : (
          <section className="list" aria-labelledby="list-h" aria-busy={works.loading}>
            <div className="list__head">
              <h2 id="list-h">{longDate(day)}</h2>
              <p className="list__count" aria-live="polite">
                {!bbox || (works.loading && !works.data)
                  ? 'Loading…'
                  : `${list.length} ${list.length === 1 ? 'job' : 'jobs'} on the road in this area`}
              </p>
              {(offRoadCount > 0 || showOffRoad) && (
                <label className="check">
                  <input type="checkbox" checked={showOffRoad} onChange={(e) => setShowOffRoad(e.target.checked)} />
                  Include off-road jobs{!showOffRoad && ` (${offRoadCount})`}
                </label>
              )}
              {dataDay && day > dataDay && (
                <p className="hint">
                  Shows the plans as of {shortDateYear(dataDay)}. Changes after that aren't loaded.
                </p>
              )}
            </div>

            {works.error && (
              <div className="notice" role="alert">
                <p>Couldn't load the works for this area: {works.error.message}</p>
                <button type="button" className="btn" onClick={works.retry}>Try again</button>
              </div>
            )}

            {!works.error && works.data && list.length === 0 && (
              <div className="empty">
                {inView.length === 0 && authorities.length > 0 ? (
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

        <footer className="panel__foot">
          {latest && <p>Data to {shortDateYear(ukDayOf(latest))}, {ukClock(latest)}.</p>}
          <p>
            Contains public sector information licensed under the{' '}
            <a href="https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/">Open Government Licence v3.0</a>,
            from the Department for Transport's Street Manager.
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
          onMove={onMove}
          onSelect={setSelected}
          onHover={setHovered}
        />
        <Legend impacts={shownImpacts} />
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
