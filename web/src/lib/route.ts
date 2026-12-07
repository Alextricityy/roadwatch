import type { LonLat, Place } from './api';

/** One end of a route: where it is, and what it's called if it was found by name or postcode rather than clicked. */
export type Stop = { at: LonLat; label: string | null };

/** What a point on the map is: the start, the destination, or a stop on the way. */
export type PointRole = 'start' | 'end' | 'via';

/** A route's points in order, each with its role. A saved route's first point is its start and its last its end. */
export function rolesOf(points: readonly LonLat[]): { at: LonLat; role: PointRole; via: number }[] {
  return points.map((at, i) => ({
    at,
    role: i === 0 ? 'start' : i === points.length - 1 ? 'end' : 'via',
    via: i - 1,
  }));
}

/** How a found place reads once chosen: "McDonald's, Newport"; a postcode or a county-less place by its name alone. */
export function placeLabel(p: Place): string {
  return p.detail ? `${p.name}, ${p.detail}` : p.name;
}

/** "Fast food in Newport", "Town in Isle of Wight", "Postcode". */
export function placeKind(p: Place): string {
  return p.detail ? `${p.kind} in ${p.detail}` : p.kind;
}

/** Whether typed text is enough to search for: three letters or digits, as the server asks. */
export function searchable(typed: string): boolean {
  return typed.replace(/[^\p{L}\p{N}]/gu, '').length >= 3;
}

/**
 * Where a new stop on the way goes among the existing ones: in the gap where it adds the least distance, so a click
 * near the middle of a route lands in the middle rather than moving the destination. Returns its index among the
 * stops on the way (0 = straight after the start).
 */
export function viaSlot(start: LonLat, via: readonly LonLat[], end: LonLat, p: LonLat): number {
  const chain = [start, ...via, end];
  let best = 0;
  let bestCost = Infinity;
  for (let i = 0; i < chain.length - 1; i++) {
    const cost = distance(chain[i]!, p) + distance(p, chain[i + 1]!) - distance(chain[i]!, chain[i + 1]!);
    if (cost < bestCost) { bestCost = cost; best = i; }
  }
  return best;
}

/** Metres between two points; flat-earth is plenty at route scale. */
export function distance([lon1, lat1]: LonLat, [lon2, lat2]: LonLat): number {
  const k = Math.cos(((lat1 + lat2) / 2) * (Math.PI / 180));
  const dx = (lon2 - lon1) * k * 111_320;
  const dy = (lat2 - lat1) * 110_574;
  return Math.hypot(dx, dy);
}
