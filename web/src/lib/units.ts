// Distances in miles and times in rough minutes: how British drivers talk about a journey.

const METRES_PER_MILE = 1609.344;

/** "10.7 miles", "1 mile", "16 miles": one decimal under 10 miles. */
export function miles(metres: number): string {
  const m = metres / METRES_PER_MILE;
  const shown = m < 10 ? Math.max(0.1, Math.round(m * 10) / 10) : Math.round(m);
  return `${shown} ${shown === 1 ? 'mile' : 'miles'}`;
}

/** "about 17 minutes", "about 1 hour 5 minutes". */
export function duration(seconds: number): string {
  const total = Math.max(1, Math.round(seconds / 60));
  const h = Math.floor(total / 60);
  const m = total % 60;
  const mins = `${m} ${m === 1 ? 'minute' : 'minutes'}`;
  if (h === 0) return `about ${mins}`;
  return `about ${h} ${h === 1 ? 'hour' : 'hours'}${m ? ` ${mins}` : ''}`;
}

/** A whole number of days in words: 365 → "a year", 730 → "2 years", 90 → "90 days". */
export function days(n: number): string {
  if (n === 1) return 'a day';
  if (n % 365 !== 0) return `${n} days`;
  return n === 365 ? 'a year' : `${n / 365} years`;
}
