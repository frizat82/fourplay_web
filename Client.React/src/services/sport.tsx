import { createContext, useContext, useMemo } from 'react';
import { sportFromHost, sportOf, type LeagueTypeValue, type SportType } from './sports';

export type { SportType } from './sports';

/** The server's LeagueType enum value for a sport. */
export const toLeagueType = (sport: SportType): LeagueTypeValue => sportOf(sport).leagueType;

interface SportsContextValue {
  sport: SportType;
  isCfb: boolean;
  isNfl: boolean;
}

const SportsContext = createContext<SportsContextValue | null>(null);

function detectSport(): SportType {
  return sportFromHost(window.location.hostname);
}

export function SportsProvider({ children }: { children: React.ReactNode }) {
  const sport = detectSport();

  const value = useMemo<SportsContextValue>(
    () => ({ sport, isCfb: sport === 'CFB', isNfl: sport === 'NFL' }),
    [sport]
  );

  return <SportsContext.Provider value={value}>{children}</SportsContext.Provider>;
}

export function useSportContext(): SportsContextValue {
  const ctx = useContext(SportsContext);
  if (!ctx) throw new Error('useSportContext must be used within a SportsProvider');
  return ctx;
}
