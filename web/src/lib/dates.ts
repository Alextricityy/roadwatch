// Days are UK calendar days as ISO strings (2026-11-16). Arithmetic runs on UTC midnights, which have no clock
// changes, so adding a day is always exactly one day. Times of day are shown in UK time.

const UK = 'Europe/London';

export type IsoDay = string;

const isoDay = /^\d{4}-\d{2}-\d{2}$/;

export function isIsoDay(s: string | null | undefined): s is IsoDay {
  if (!s || !isoDay.test(s)) return false;
  const d = new Date(`${s}T00:00:00Z`);
  return !Number.isNaN(d.getTime()) && d.toISOString().startsWith(s);
}

// en-CA formats as yyyy-mm-dd.
const ukDay = new Intl.DateTimeFormat('en-CA', { timeZone: UK, year: 'numeric', month: '2-digit', day: '2-digit' });
const ukTime = new Intl.DateTimeFormat('en-GB', { timeZone: UK, hour: 'numeric', minute: '2-digit', hour12: true });

/** Today's date in the UK, whatever the browser's time zone. */
export const ukToday = (now: Date = new Date()): IsoDay => ukDay.format(now);

/** The UK day an instant falls on. */
export const ukDayOf = (instant: string): IsoDay => ukDay.format(new Date(instant));

/** "4:46pm" in UK time. */
export const ukClock = (instant: string) => ukTime.format(new Date(instant)).replace(/\s/g, '').toLowerCase();

export function addDays(day: IsoDay, n: number): IsoDay {
  const d = new Date(`${day}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
}

export function daysBetween(from: IsoDay, to: IsoDay): number {
  return Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000);
}

/** The Monday on or before the day. */
export function mondayOf(day: IsoDay): IsoDay {
  const dow = new Date(`${day}T00:00:00Z`).getUTCDay(); // 0 = Sunday
  return addDays(day, -((dow + 6) % 7));
}

const fmt = (o: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat('en-GB', { timeZone: 'UTC', ...o });
const weekdayShort = fmt({ weekday: 'short' });
const dayMonth = fmt({ day: 'numeric', month: 'short' });
const dayMonthYear = fmt({ day: 'numeric', month: 'short', year: 'numeric' });
const longDay = fmt({ weekday: 'long', day: 'numeric', month: 'long' });

const utc = (day: IsoDay) => new Date(`${day}T00:00:00Z`);

/** "Mon" */
export const weekday = (day: IsoDay) => weekdayShort.format(utc(day));
/** "16 Nov" */
export const shortDate = (day: IsoDay) => dayMonth.format(utc(day));
/** "16 Nov 2026" */
export const shortDateYear = (day: IsoDay) => dayMonthYear.format(utc(day));
/** "Monday 16 November" */
export const longDate = (day: IsoDay) => longDay.format(utc(day));

/**
 * A works window as people say it: "2 Nov to 2 Feb". DfT's end for a date-only end is the following midnight, so
 * the end shown is the last day the works are on, not the day after.
 */
export function span(start: string | null, end: string | null): string {
  if (!start && !end) return 'Dates not given';
  const from = start ? shortDate(ukDayOf(start)) : 'an unknown date';
  if (!end) return `From ${from}`;
  const to = shortDate(lastDay(end));
  return from === to ? from : `${from} to ${to}`;
}

/** The last UK day an end instant covers: an end at midnight means the day before. */
export function lastDay(end: string): IsoDay {
  const day = ukDayOf(end);
  return ukClock(end) === '12:00am' ? addDays(day, -1) : day;
}
