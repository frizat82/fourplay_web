
/**
 * frizat-fcx.2: every sport's plain facts in one place, looked up instead of branched on. A
 * two-way `sport === 'CFB' ? x : nfl` branch silently treats any other sport as NFL. Mirrors the
 * server's Shared/Models/Sports.
 */
//
// Each entry: sport (what the app calls it), key (the lowercase key components take, for logos
// and art), leagueType / enumName (the server's LeagueType value and name, as numeric and string
// DTO fields carry it), displayName (how a sentence names it), subdomain (the one that serves it;
// null for the bare domain). The sport types below derive from this table, so a new entry is the
// only change that adds a sport here.
export const SPORTS = [
  { sport: 'NFL', key: 'nfl', leagueType: 0, enumName: 'Nfl', displayName: 'NFL', subdomain: null },
  { sport: 'CFB', key: 'cfb', leagueType: 1, enumName: 'Cfb', displayName: 'college football', subdomain: 'cfb' },
] as const satisfies readonly {
  sport: string; key: string; leagueType: number; enumName: string; displayName: string; subdomain: string | null;
}[];

export type SportDefinition = (typeof SPORTS)[number];
export type SportType = SportDefinition['sport'];
export type SportKey = SportDefinition['key'];
export type LeagueTypeValue = SportDefinition['leagueType'];

/** The sport served on the bare domain (no subdomain). */
export const DEFAULT_SPORT: SportType = 'NFL';

export function sportOf(sport: SportType): SportDefinition {
  const definition = SPORTS.find((d) => d.sport === sport);
  if (!definition) throw new Error(`No sport definition for ${sport}`);
  return definition;
}

/** The sport a host serves: the one whose subdomain it starts with, else the bare domain's. */
export function sportFromHost(hostname: string): SportType {
  const host = hostname.toLowerCase();
  return SPORTS.find((d) => d.subdomain !== null && host.startsWith(`${d.subdomain}.`))?.sport ?? DEFAULT_SPORT;
}

/** The sport for a component's lowercase key ('cfb'). */
export function sportOfKey(key: SportKey): SportType {
  const definition = SPORTS.find((d) => d.key === key);
  if (!definition) throw new Error(`No sport definition for ${key}`);
  return definition.sport;
}
