import { useEffect, useRef } from 'react';
import type { WorkDetail as Detail, WorkProps } from '../lib/api';
import { type IsoDay, lastDay, longDate, shortDate, span, ukClock, ukDayOf } from '../lib/dates';
import {
  eventLabel,
  impactLabel,
  titleCase,
  trafficManagementLabel,
  workCategoryLabel,
  workStatusLabel,
} from '../lib/words';
import { Chevron } from './DayStrip';
import { ImpactSwatch } from './WorkList';

type Props = {
  /** What the list knows (shown straight away, and the impact on the chosen day). */
  summary: WorkProps | null;
  detail: Detail | null;
  error: string | null;
  day: IsoDay;
  onBack: () => void;
};

export function WorkDetail({ summary, detail, error, day, onBack }: Props) {
  const heading = useRef<HTMLHeadingElement>(null);
  const p = detail?.properties ?? summary;
  const ref = p?.workReference;

  // Move focus to the heading when a work opens, so screen readers and keyboards land on it.
  useEffect(() => heading.current?.focus(), [ref]);

  return (
    <article className="detail">
      <button type="button" className="back" onClick={onBack}>
        <Chevron dir="left" /> All works
      </button>

      {!p && !error && <p className="muted">Loading the works…</p>}
      {error && <p className="notice" role="alert">{error}</p>}

      {p && (
        <>
          <h2 className="detail__street" ref={heading} tabIndex={-1}>
            {titleCase(p.streetName) || 'Street not given'}
            {p.town && <span className="detail__town">{titleCase(p.town)}</span>}
          </h2>

          {summary && (
            <p className="detail__impact">
              <ImpactSwatch impact={summary.impact} />
              <span>
                {impactLabel[summary.impact]} <span className="muted">on {longDate(day)}</span>
              </span>
            </p>
          )}
          {p.overrunning && (
            <p className="notice">
              Overrunning: still in progress after its planned end{p.plannedEnd ? ` on ${shortDate(lastDay(p.plannedEnd))}` : ''}.
            </p>
          )}

          <dl className="facts">
            <dt>Who</dt>
            <dd>{titleCase(p.promoter) || 'Not given'}</dd>
            <dt>Planned</dt>
            <dd>{span(p.plannedStart, p.plannedEnd)}</dd>
            {p.actualStart && (
              <>
                <dt>Actual</dt>
                <dd>{span(p.actualStart, p.actualEnd).replace(/^From /, 'Started ')}</dd>
              </>
            )}
            <dt>Traffic control</dt>
            <dd>{trafficManagementLabel(p.trafficManagement)}</dd>
            <dt>Status</dt>
            <dd>{workStatusLabel(p.workStatus)}, {workCategoryLabel(p.workCategory).toLowerCase()} works</dd>
            {detail && (
              <>
                <dt>Council</dt>
                <dd>{titleCase(detail.properties.highwayAuthority)}</dd>
                <dt>Permit</dt>
                <dd className="ref">{detail.properties.permitReference ?? p.workReference}</dd>
              </>
            )}
          </dl>

          {detail && detail.properties.timeline.length > 0 && (
            <section className="timeline" aria-labelledby="timeline-h">
              <h3 id="timeline-h">What's changed</h3>
              <ol>
                {detail.properties.timeline.map((t, i) => {
                  const prev = detail.properties.timeline[i - 1];
                  const changed = !prev || prev.trafficManagement !== t.trafficManagement;
                  const onDay = ukDayOf(t.at) === day;
                  return (
                    <li key={`${t.at}-${i}`} className={`${changed ? 'is-change' : ''}${onDay ? ' is-on-day' : ''}`}>
                      <ImpactSwatch impact={t.impact} />
                      <span className="timeline__what">
                        {eventLabel(t.eventType)}
                        {changed && <span className="timeline__tm">{trafficManagementLabel(t.trafficManagement)}</span>}
                      </span>
                      <time dateTime={t.at} className="timeline__when">
                        {shortDate(ukDayOf(t.at))}, {ukClock(t.at)}
                      </time>
                    </li>
                  );
                })}
              </ol>
            </section>
          )}
        </>
      )}
    </article>
  );
}
