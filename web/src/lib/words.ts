// Plain-English names for what DfT's codes mean to someone driving.

export const impacts = ['Closure', 'High', 'Medium', 'Low', 'None', 'Unknown'] as const;
export type Impact = (typeof impacts)[number];

/** Higher is worse. */
export const impactRank: Record<Impact, number> = { Closure: 5, High: 4, Medium: 3, Low: 2, None: 1, Unknown: 0 };

export const impactLabel: Record<Impact, string> = {
  Closure: 'Road closed',
  High: 'Lanes closed',
  Medium: 'Signals or stop/go',
  Low: 'Slight delays',
  None: 'Off the road',
  Unknown: 'Not stated',
};

/** One-hue sequential ramp, darkest is worst (checked for colour-blind separation). Off-road works are grey. */
export const impactColour: Record<Impact, string> = {
  Closure: '#67001F',
  High: '#B0172A',
  Medium: '#DE5A3A',
  Low: '#F4A582',
  None: '#A3A8AD',
  Unknown: '#C9CDD1',
};

/** Works that change how you drive: everything but footway-only works. */
export const affectsTraffic = (i: Impact) => i !== 'None';

const trafficManagement: Record<string, string> = {
  road_closure: 'Road closed',
  lane_closure: 'Lane closed',
  contra_flow: 'Contraflow',
  multi_way_signals: 'Multi-way signals',
  two_way_signals: 'Two-way signals',
  stop_go_boards: 'Stop/go boards',
  convoy_workings: 'Convoy working',
  temp_obstruction_15_minute_delay: 'Obstruction, up to 15 minutes',
  priority_working: 'Priority working',
  give_and_take: 'Give and take',
  some_carriageway_incursion: 'Partly in the road',
  no_carriageway_incursion: 'Off the road',
};

export const trafficManagementLabel = (ref: string | null) =>
  ref ? (trafficManagement[ref] ?? sentence(ref)) : 'Not stated';

const events: Record<string, string> = {
  PERMIT_SUBMITTED: 'Permit applied for',
  PERMIT_GRANTED: 'Permit granted',
  PERMIT_REFUSED: 'Permit refused',
  PERMIT_CANCELLED: 'Permit cancelled',
  PERMIT_REVOKED: 'Permit revoked',
  PERMIT_ALTERATION_SUBMITTED: 'Change applied for',
  PERMIT_ALTERATION_GRANTED: 'Change approved',
  PERMIT_ALTERATION_REFUSED: 'Change refused',
  WORK_START: 'Works started',
  WORK_STOP: 'Works finished',
  WORK_START_REVERTED: 'Start withdrawn',
  WORK_STOP_REVERTED: 'Finish withdrawn',
  CURRENT_TRAFFIC_MANAGEMENT_UPDATED: 'Traffic management changed',
};

export const eventLabel = (type: string) => events[type] ?? sentence(type);

const statuses: Record<string, string> = {
  planned: 'Planned',
  in_progress: 'In progress',
  completed: 'Finished',
  cancelled: 'Cancelled',
};

export const workStatusLabel = (s: string | null) => (s ? (statuses[s] ?? sentence(s)) : 'Not stated');

const categories: Record<string, string> = {
  immediate_emergency: 'Emergency',
  immediate_urgent: 'Urgent',
  major: 'Major',
  standard: 'Standard',
  minor: 'Minor',
  hs2_highway: 'HS2',
};

export const workCategoryLabel = (s: string | null) => (s ? (categories[s] ?? sentence(s)) : 'Not stated');

/** SOME_CODE or some_code to "Some code". */
export function sentence(code: string): string {
  const s = code.replace(/_/g, ' ').toLowerCase().trim();
  return s.charAt(0).toUpperCase() + s.slice(1);
}

const smallWords = new Set(['of', 'on', 'upon', 'the', 'and', 'in', 'under', 'by', 'at', 'cum', 'le', 'de', 'la']);

/** Initials that utility companies and councils go by, kept in capitals. */
const acronyms = new Set([
  'bt', 'sse', 'ssepd', 'sgn', 'ukpn', 'gtc', 'ngn', 'wpd', 'enw', 'edf', 'kcom', 'catv', 'spen', 'npg', 'buuk',
  'igt', 'esp', 'uk', 'hs2', 'nhs', 'cctv', 'tfl', 'plc', 'ltd', 'llp',
]);

/**
 * DfT sends names in capitals: "ISLE OF WIGHT COUNCIL" to "Isle of Wight Council", "ST. JOHN'S ROAD" to
 * "St. John's Road", "BT" stays "BT".
 */
export function titleCase(s: string | null): string {
  if (!s) return '';
  return s
    .toLowerCase()
    .replace(/(^|[\s\-(/])(\p{L}[\p{L}\p{N}'.]*)/gu, (_m, p: string, word: string, offset: number) => {
      const bare = word.replace(/\.$/, '');
      if (acronyms.has(bare)) return p + (bare === 'plc' || bare === 'ltd' || bare === 'llp' ? cap(word) : word.toUpperCase());
      return offset > 0 && smallWords.has(word) ? p + word : p + cap(word);
    });
}

const cap = (w: string) => w.charAt(0).toUpperCase() + w.slice(1);
