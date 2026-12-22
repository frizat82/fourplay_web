import { isGameDecided, computeHomeCovers, computeAwayCovers, computeOverWins, computeUnderWins } from '../utils/gameHelpers';
import type { EspnWeather } from '../types/espn';
import type { LiveGame } from '../types/liveGame';
import type { PickType } from '../types/picks';
import type { MemberPickCountDto } from '../types/league';

export type { PickType };

/** Canonical game status — both adapters normalize to this before populating GameView */
export type GameStatusValue = 'final' | 'in_progress' | 'halftime' | 'scheduled' | null;

/** Optional inputs that must never fail a whole page load (live situation, demo's frozen fixture)
 * — both adapters use this rather than each hand-rolling a catch. */
export async function orFallback<T>(fetch: () => Promise<T>, fallback: T): Promise<T> {
  try { return await fetch(); } catch { return fallback; }
}

/**
 * Caches an async fetch's resolved value for the lifetime of the closure it's created in —
 * both nflAdapter.ts (getCurrentWeek, control table) and cfbAdapter.ts (getCurrentSlate, slate)
 * need the exact same "resolve once per adapter instance, reuse thereafter" behavior so a single
 * page load doesn't re-fetch "what's current" on every games/scores/season-year call. Caches the
 * in-flight PROMISE, not just the resolved value — two calls made before the first resolves (e.g.
 * loadCurrentGames and currentSeasonYear firing close together on the same page) share one
 * request instead of each independently kicking off their own. A rejected fetch is NOT cached —
 * the next call retries, rather than pinning a transient failure (network blip, brief DB outage)
 * for the rest of the adapter's lifetime.
 */
export function memoizeOnce<T>(fetch: () => Promise<T>): () => Promise<T> {
  let promise: Promise<T> | undefined;
  return () => {
    if (!promise) {
      promise = fetch().catch((err: unknown) => { promise = undefined; throw err; });
    }
    return promise;
  };
}

/**
 * memoizeOnce per key — one in-flight/resolved promise per key (e.g. per season), same
 * don't-cache-a-failure rule. Shared by both adapters' per-season row fetches.
 */
export function memoizeByKey<K, T>(fetch: (key: K) => Promise<T>): (key: K) => Promise<T> {
  const byKey = new Map<K, () => Promise<T>>();
  return (key: K) => {
    let get = byKey.get(key);
    if (!get) { get = memoizeOnce(() => fetch(key)); byKey.set(key, get); }
    return get();
  };
}

/**
 * Hide other users' picks for games that haven't started yet.
 * The caller's own picks are always visible (so they can confirm their submission).
 * Once a game kicks off, picks for that game become visible to everyone — mirroring
 * the write-side kickoff lock in AddPicks.
 */
export function revealPicksForStartedGames(allPicks: PickView[], games: GameView[], userId: string): PickView[] {
  const now = new Date();
  // Matched by team abbreviation, never gameId (frizat-z3a: the same fragile-id-join pattern
  // PicksPage.tsx/ScoresPage.tsx had to drop) — a team plays at most one game per week/slate, so
  // its home/away abbreviations are already a complete, unambiguous "has this pick's game
  // started" key.
  const startedTeams = new Set(
    games
      .filter(g => {
        // ESPN confirmed the game is underway or finished
        if (isGameDecided(g.gameStatus)) return true;
        // ESPN still says scheduled but kickoff time has passed — cache is stale
        if (g.gameStatus === 'scheduled' && g.gameTime != null && new Date(g.gameTime) <= now) return true;
        return false;
      })
      .flatMap(g => [g.homeTeam, g.awayTeam])
  );
  return allPicks.filter(p => p.userId === userId || startedTeams.has(p.team));
}

/**
 * Kickoff time ascending; among games at the same kickoff time, the best (lowest-numbered) AP
 * rank of either team first, unranked/no-rank games last. Shared by PicksPage and ScoresPage —
 * both render games through this one function, so it applies identically to both sports. CFB is
 * the only adapter that ever populates homeRank/awayRank; NFL's games always have both undefined,
 * so the rank tiebreaker is inert there and this reduces to a pure time sort.
 */
export function sortGamesByTimeThenRank(games: GameView[]): GameView[] {
  // null, not Infinity, for "no rank" — Infinity - Infinity is NaN, an unspecified
  // Array.sort comparator result (ECMA-262 leaves ordering undefined for a non-total-order
  // comparator), which two unranked games at the same kickoff time would hit constantly.
  const bestRank = (g: GameView): number | null => {
    const ranks = [g.homeRank, g.awayRank].filter((r): r is number => r != null);
    return ranks.length > 0 ? Math.min(...ranks) : null;
  };
  return [...games].sort((a, b) => {
    const timeDiff = new Date(a.gameTime).getTime() - new Date(b.gameTime).getTime();
    if (timeDiff !== 0) return timeDiff;
    const rankA = bestRank(a);
    const rankB = bestRank(b);
    if (rankA === rankB) return 0; // both unranked, or (impossible in practice) tied rank
    if (rankA === null) return 1;
    if (rankB === null) return -1;
    return rankA - rankB;
  });
}

export interface GameView {
  id: string;
  homeTeam: string;
  awayTeam: string;
  homeSpread: number | null;
  awaySpread: number | null;
  // Over and Under are independently juiced (see gameHelpers.ts's computeOverWins/
  // computeUnderWins) and are NOT the same number once juice is nonzero.
  overThreshold: number | null;
  underThreshold: number | null;
  homeScore: number | null;
  awayScore: number | null;
  gameStatus: GameStatusValue;
  gameTime: string;
  weather?: { displayValue: string; conditionId?: string; temperatureF?: number };
  homeRecord?: string;
  awayRecord?: string;
  // Scores page extras
  // situation is the ball/down-distance detail FieldPosition renders — genuinely null (not
  // fabricated) whenever ESPN's live feed omits it (frizat-66c). period/displayClock are a
  // SEPARATE, independently-populated concern (ScoresPage's "Q3 8:42" status line) sourced from
  // LiveGame's own top-level fields, not nested inside situation — ESPN (and our LiveGame model)
  // already keeps these two apart; do not re-merge them into one object.
  situation?: import('../types/liveGame').GameSituation | null;
  period?: number;
  displayClock?: string;
  // Set once a game kicks off: final result once it's final, "covering right now" while it's live
  // (check gameStatus before treating it as decided). null before kickoff or with no odds.
  homeCovers?: boolean | null;
  awayCovers?: boolean | null;  // computed independently — NOT !homeCovers (teased spreads aren't mirror images)
  overWins?: boolean | null;
  underWins?: boolean | null;  // computed independently — NOT !overWins (see computeUnderWins)
  /** When the spread was first posted (DateCreated). Undefined where the adapter's spread source
   *  doesn't carry it — NFL's spreadBatch endpoint returns computed, juice-adjusted odds rather
   *  than the raw NflSpreads entity, so it isn't available there today. */
  spreadPostedAt?: string | null;
  /** AP Top 25 rank (1-25), null/undefined when unranked. CFB-only — NFL has no polls. */
  homeRank?: number | null;
  awayRank?: number | null;
}

/** Live games by matchup, for toGameView. */
export function liveGamesByMatchup(liveGames: LiveGame[]): Map<string, LiveGame> {
  return new Map(liveGames.map(g => [`${g.homeTeam}-${g.awayTeam}`, g]));
}

/** ESPN's weather for a game, as GameView carries it. */
export function espnWeather(weather: EspnWeather | null | undefined): GameView['weather'] {
  return weather
    ? { displayValue: weather.displayValue, conditionId: weather.conditionId, temperatureF: weather.temperature }
    : undefined;
}

/**
 * Finishes a GameView from what an adapter read: who covers, and the live situation and clock.
 * situation and period/displayClock are independently nullable (frizat-66c) — ESPN omits the
 * situation at halftime or between snaps while the clock is still there; never derive one from
 * the other.
 */
export function toGameView(
  game: Omit<GameView, 'homeCovers' | 'awayCovers' | 'overWins' | 'underWins' | 'situation' | 'period' | 'displayClock'>,
  liveGames?: Map<string, LiveGame>,
): GameView {
  const { gameStatus: status, homeScore, awayScore } = game;
  const live = liveGames?.get(`${game.homeTeam}-${game.awayTeam}`);
  return {
    ...game,
    homeCovers: computeHomeCovers(status, game.homeSpread, homeScore, awayScore),
    awayCovers: computeAwayCovers(status, game.awaySpread, homeScore, awayScore),
    overWins: computeOverWins(status, game.overThreshold, homeScore, awayScore),
    underWins: computeUnderWins(status, game.underThreshold, homeScore, awayScore),
    situation: live?.situation ?? null,
    period: live?.period,
    displayClock: live?.displayClock,
  };
}

/** The Scores page's two pick lists: everyone's for games that have started, and the caller's own. */
export function splitScoresPicks(picks: PickView[], games: GameView[], userId: string) {
  return { allPicks: revealPicksForStartedGames(picks, games, userId), userPicks: picks.filter(p => p.userId === userId) };
}

export interface PickView {
  gameId: string;
  team: string;
  pickType: PickType;
  userId: string;
  userName: string;
}

/** Keys the server's submitted-pick counts by userId; a member with no entry has made 0 picks. */
export function pickCountsToMap(counts: MemberPickCountDto[]): Map<string, number> {
  return new Map(counts.map(c => [c.userId, c.pickCount]));
}

export interface MissingPicksResult {
  /** Picks made this week/slate, keyed by userId. A member with no entry has made 0 picks. */
  picksByUser: Map<string, number>;
  /** Required pick count for the current week/slate, or null when there's no current week/slate
   *  to resolve (e.g. off-season) — callers should show no indicator at all in that case, not
   *  treat every member as missing. */
  requiredPicks: number | null;
  /** Human-readable label for the resolved current week/slate (e.g. "Week 12"), or null when
   *  there's no current week/slate to resolve (e.g. off-season) — mirrors requiredPicks' own
   *  null case exactly, since both come from the same resolution. frizat-4bv: lets a caller show
   *  the real current week instead of a generic static label like "This Week". */
  weekLabel: string | null;
}

export interface WeekState {
  season: number;
  /** Our own week number: NFL's WeekId (1-22), CFB's slate number (1-18) — the control table's key. */
  week: number;
  isPostSeason: boolean;
}

/**
 * One week of a season as its control-table row defines it (frizat-d47): its number, its name,
 * and whether it's postseason. The week selector is built from these, never from constants.
 */
export interface SeasonWeek {
  week: number;
  label: string;
  isPostSeason: boolean;
}

/**
 * React Query key for a league's picks-page data. weekState null = the live current week, which
 * PicksPage and PicksIsland share as one cache entry — build it here, never by hand, so the two
 * can't drift apart and silently double-fetch.
 */
export const picksQueryKey = (sport: SportAdapter['sport'], leagueId: number | null, userId: string | undefined, weekState: WeekState | null) =>
  [sport, 'picks', leagueId, userId, weekState] as const;

export interface LoadedWeek extends WeekState {
  games: GameView[];
  userPicks: PickView[];
  hasOdds: boolean;
  requiredPicks: number;
  /** The week's name, from its control-table row */
  weekLabel: string;
}

export interface LoadedScores extends WeekState {
  games: GameView[];
  allPicks: PickView[];
  userPicks: PickView[];
  hasOdds: boolean;
  hasActiveGames: boolean;
  requiredPicks: number;
  weekLabel: string;
}

export interface SportAdapter {
  // Picks page
  loadCurrentGames(leagueId: number, userId: string): Promise<LoadedWeek>;
  loadHistoricalGames(leagueId: number, userId: string, week: WeekState): Promise<LoadedWeek | null>;
  submitPicks(leagueId: number, state: WeekState, picks: { gameId: string; team: string; pickType: PickType }[]): Promise<void>;
  // Self-service removal of one of the caller's own picks — any time before its game kicks off
  // (the server is the authoritative guard; this never trusts client-side lock state alone).
  // Throws on failure (cap/lock rejection, network error) so the caller can roll back its
  // optimistic UI update.
  removePick(leagueId: number, state: WeekState, pick: { gameId: string; team: string; pickType: PickType }): Promise<void>;
  clearPicks(leagueId: number, state: WeekState): Promise<PickView[]>;
  loadJerseys?(season: number, week: number): Promise<Record<string, string>>;

  // Scores page
  loadCurrentScores(leagueId: number, userId: string): Promise<LoadedScores>;
  loadHistoricalScores(leagueId: number, userId: string, week: WeekState): Promise<LoadedScores | null>;

  // Commissioner "who's missing picks" view (frizat-6sc/frizat-8ni) — reuses this adapter's own
  // memoized current-week/slate resolution, same as loadCurrentGames/loadCurrentScores, rather
  // than re-resolving "what's current" from scratch via a second, competing mechanism.
  getMissingPicks(leagueId: number): Promise<MissingPicksResult>;

  // Shared config
  /** Stable sport identifier — used as the React Query cache key prefix */
  sport: 'nfl' | 'cfb';
  pollIntervalMs: number;
  /** SSE endpoint URL for live score push. Both nflAdapter and cfbAdapter set a real one today
   * (CFB's is /api/cfb/live-stream); undefined only for an adapter with no SSE support at all. */
  sseUrl?: string;
  // loadJerseys is optional — if defined, PicksPage shows jerseys when data is non-empty
  weekSelectorConfig: {
    minSeason: number;
  };
  /** A season's weeks from its control-table rows — what the week selector offers and names. */
  loadSeasonWeeks(season: number): Promise<SeasonWeek[]>;
  currentSeasonYear(): Promise<number>;
  /**
   * Starts the adapter's memoized current week/slate fetch without waiting on it — called when an
   * adapter-driven route mounts so it overlaps the session's league fetch rather than queueing
   * behind it. Fire-and-forget: a failure is swallowed here (memoizeOnce doesn't cache it), so
   * the next real load retries and surfaces it through its own query.
   */
  prefetchCurrentWeek(): void;
}
