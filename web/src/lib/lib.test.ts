import { describe, expect, it } from 'vitest';
import { addDays, daysBetween, isIsoDay, mondayOf, span, ukClock, ukDayOf, ukToday } from './dates';
import { days, duration, miles } from './units';
import { formatUrl, parseUrl, routeLink } from './url';
import { eventLabel, titleCase, trafficManagementLabel } from './words';

describe('dates', () => {
  it('knows the UK day whatever the browser zone', () => {
    // 23:30 UTC on 1 Jul is 00:30 on 2 Jul in BST; in December UTC and the UK agree.
    expect(ukToday(new Date('2026-07-01T23:30:00Z'))).toBe('2026-07-02');
    expect(ukToday(new Date('2026-12-01T23:30:00Z'))).toBe('2026-12-01');
  });

  it('adds days across the clock change without drifting', () => {
    expect(addDays('2026-10-24', 2)).toBe('2026-10-26');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
    expect(daysBetween('2026-11-01', '2026-11-30')).toBe(29);
  });

  it('finds the Monday of a week', () => {
    expect(mondayOf('2026-11-16')).toBe('2026-11-16'); // a Monday
    expect(mondayOf('2026-11-22')).toBe('2026-11-16'); // a Sunday
  });

  it('validates days', () => {
    expect(isIsoDay('2026-11-16')).toBe(true);
    expect(isIsoDay('2026-02-30')).toBe(false);
    expect(isIsoDay('16/11/2026')).toBe(false);
  });

  it('shows times in UK time', () => {
    expect(ukClock('2026-11-13T14:46:09Z')).toBe('2:46pm');
    expect(ukClock('2026-07-01T23:30:00Z')).toBe('12:30am');
    expect(ukDayOf('2026-07-01T23:30:00Z')).toBe('2026-07-02');
  });

  it('shows a date-only end as the last day, not the next midnight', () => {
    // High Street, Godshill: planned 2 Nov to the end of 2 Feb.
    expect(span('2026-11-02T00:00:00Z', '2027-02-03T00:00:00Z')).toBe('2 Nov to 2 Feb');
    expect(span('2026-11-15T10:15:00Z', '2026-11-15T16:00:00Z')).toBe('15 Nov');
    expect(span('2026-11-15T10:15:00Z', null)).toBe('From 15 Nov');
  });
});

describe('url', () => {
  it('round-trips a shared view', () => {
    const url = formatUrl({ day: '2026-11-16', work: 'RF102BT0501000034598', route: null, view: { zoom: 13, lat: 50.63123, lon: -1.25101 } });
    expect(url).toBe('?day=2026-11-16&work=RF102BT0501000034598#map=13/50.6312/-1.251');
    const [search, hash] = url.split('#');
    expect(parseUrl(search!, `#${hash}`)).toEqual({
      day: '2026-11-16',
      work: 'RF102BT0501000034598',
      route: null,
      view: { zoom: 13, lat: 50.6312, lon: -1.251 },
    });
  });

  it('keeps a route token in the fragment, never the query', () => {
    const url = formatUrl({ day: null, work: null, route: 'Abc123_-xyzABC123_-xy', view: { zoom: 12, lat: 50.6, lon: -1.2 } });
    expect(url).toBe('#route=Abc123_-xyzABC123_-xy&map=12/50.6/-1.2');
    expect(parseUrl('', `#${url.split('#')[1]}`).route).toBe('Abc123_-xyzABC123_-xy');
    expect(routeLink('https://roadwatch.example', 'isle-of-wight-demo')).toBe('https://roadwatch.example/#route=isle-of-wight-demo');
  });

  it('ignores anything malformed', () => {
    expect(parseUrl('?day=yesterday&work=<script>', '#route=../x&map=99/0/0')).toEqual({ day: null, work: null, route: null, view: null });
  });
});

describe('units', () => {
  it('gives distances in miles, as road signs do', () => {
    expect(miles(17298)).toBe('11 miles');
    expect(miles(6177)).toBe('3.8 miles');
    expect(miles(1609.344)).toBe('1 mile');
    expect(miles(25_000)).toBe('16 miles');
    expect(miles(150)).toBe('0.1 miles');
  });

  it('says how long a route is kept in words', () => {
    expect(days(365)).toBe('a year');
    expect(days(730)).toBe('2 years');
    expect(days(90)).toBe('90 days');
    expect(days(1)).toBe('a day');
  });

  it('rounds journey times like people say them', () => {
    expect(duration(1025)).toBe('about 17 minutes');
    expect(duration(40)).toBe('about 1 minute');
    expect(duration(3900)).toBe('about 1 hour 5 minutes');
  });
});

describe('words', () => {
  it('names codes in plain English, with a fallback', () => {
    expect(trafficManagementLabel('two_way_signals')).toBe('Two-way signals');
    expect(trafficManagementLabel('something_new')).toBe('Something new');
    expect(eventLabel('WORK_STOP')).toBe('Works finished');
    expect(eventLabel('PERMIT_MODIFICATION_REQUEST')).toBe('Permit modification request');
  });

  it('title-cases DfT capitals', () => {
    expect(titleCase('HIGH STREET')).toBe('High Street');
    expect(titleCase("ST. JOHN'S ROAD")).toBe("St. John's Road");
    expect(titleCase('ISLE OF WIGHT COUNCIL')).toBe('Isle of Wight Council');
    expect(titleCase('STRATFORD-UPON-AVON')).toBe('Stratford-upon-Avon');
    expect(titleCase('THE STRAND')).toBe('The Strand');
    expect(titleCase('BT')).toBe('BT');
    expect(titleCase('SCOTTISH AND SOUTHERN POWER DISTRIBUTION (SSEPD)')).toBe('Scottish and Southern Power Distribution (SSEPD)');
    expect(titleCase('SOUTHERN GAS NETWORKS PLC')).toBe('Southern Gas Networks Plc');
  });
});
