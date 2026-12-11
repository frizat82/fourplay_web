import { describe, expect, it } from 'vitest';
import { SPORTS, sportFromHost, sportOf, sportOfKey } from '../services/sports';
import { toLeagueType } from '../services/sport';

// frizat-fcx.2: every sport-specific fact in one table, looked up instead of branched on, so a new
// sport (CBB) can't silently be treated as NFL. Mirrors the server's Shared/Models/Sports.
describe('sports', () => {
  // Over the table itself, so a new sport is checked the moment it's added.
  it.each(SPORTS.map((d) => d.sport))('%s has exactly one definition, key, value and subdomain', (sport) => {
    const definition = sportOf(sport);
    expect(SPORTS.filter((d) => d.sport === sport)).toHaveLength(1);
    expect(sportOfKey(definition.key)).toBe(sport);
    expect(SPORTS.filter((d) => d.leagueType === definition.leagueType)).toHaveLength(1);
    expect(SPORTS.filter((d) => d.subdomain === definition.subdomain)).toHaveLength(1);
    // Served on its own subdomain (or the bare domain).
    expect(sportFromHost(definition.subdomain ? `${definition.subdomain}.ivleague.xyz` : 'ivleague.xyz')).toBe(sport);
  });

  it('gives each sport its own server enum value, as the server numbers them', () => {
    expect(toLeagueType('NFL')).toBe(0);
    expect(toLeagueType('CFB')).toBe(1);
    expect(sportOf('NFL').enumName).toBe('Nfl');
    expect(sportOf('CFB').enumName).toBe('Cfb');
  });

  it.each([
    ['ivleague.xyz', 'NFL'],
    ['dev.ivleague.xyz', 'NFL'],
    ['localhost', 'NFL'],
    ['cfb.ivleague.xyz', 'CFB'],
    ['cfb.dev.ivleague.xyz', 'CFB'],
    ['cfb.localhost', 'CFB'],
    // A host that merely starts with a sport's name isn't that sport's subdomain.
    ['cfbfan.example.com', 'NFL'],
  ] as const)('%s serves %s', (host, sport) => {
    expect(sportFromHost(host)).toBe(sport);
  });
});
