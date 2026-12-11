import type { SportType } from './sport';

/** The plain facts about one sport. */
export interface SportDefinition {
  sport: SportType;
  /** The lowercase key components take ('nfl'), for logos and art. */
  key: 'nfl' | 'cfb';
  /** The server's LeagueType value, as numeric DTO fields carry it. */
  leagueType: 0 | 1;
  /** The server's LeagueType name, as string DTO fields carry it. */
  enumName: 'Nfl' | 'Cfb';
  /** The subdomain that serves it ('cfb' for cfb.ivleague.xyz); null for the bare domain. */
  subdomain: string | null;
}

/**
 * frizat-fcx.2: every sport's plain facts in one place, looked up instead of branched on. A
 * two-way `sport === 'CFB' ? x : nfl` branch silently treats any other sport as NFL. Mirrors the
 * server's Shared/Models/Sports.
 */
export const SPORTS: readonly SportDefinition[] = [
  { sport: 'NFL', key: 'nfl', leagueType: 0, enumName: 'Nfl', subdomain: null },
  { sport: 'CFB', key: 'cfb', leagueType: 1, enumName: 'Cfb', subdomain: 'cfb' },
];

export function sportOf(sport: SportType): SportDefinition {
  const definition = SPORTS.find((d) => d.sport === sport);
  if (!definition) throw new Error(`No sport definition for ${sport}`);
  return definition;
}

/** The sport a host serves: the one whose subdomain it starts with, else the bare domain's. */
export function sportFromHost(hostname: string): SportType {
  const host = hostname.toLowerCase();
  const bySubdomain = SPORTS.find((d) => d.subdomain !== null && host.startsWith(`${d.subdomain}.`));
  return (bySubdomain ?? SPORTS.find((d) => d.subdomain === null)!).sport;
}
