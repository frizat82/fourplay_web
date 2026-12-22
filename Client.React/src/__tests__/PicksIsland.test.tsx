import { render, screen, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { vi } from 'vitest';
import { MemoryRouter } from 'react-router-dom';
import PicksIsland from '../components/PicksIsland';
import type { SportAdapter, LoadedWeek, GameView } from '../services/sportAdapter';
import type { LeagueUserMappingDto } from '../types/league';
import { mockLeagueJuiceEmpty } from '../test/fixtures';


const sessionState = {
  availableLeagues: [] as LeagueUserMappingDto[],
  leaguesLoaded: true,
};

vi.mock('../services/session', () => ({ useSession: () => sessionState }));
vi.mock('../services/auth', () => ({ useAuth: () => ({ user: { userId: 'user-1', name: 'Alice', claims: [] } }) }));

vi.mock('../api/league', () => ({ getLeagueJuice: vi.fn() }));
import { getLeagueJuice } from '../api/league';
const mockedGetLeagueJuice = vi.mocked(getLeagueJuice);

function makeLeague(leagueId: number, leagueName: string): LeagueUserMappingDto {
  return { id: leagueId, leagueId, userId: 'user-1', leagueName, leagueType: 0, dateCreated: '' };
}

function makeLoadedWeek(overrides: Partial<LoadedWeek> = {}): LoadedWeek {
  return {
    season: 2025, week: 3, isPostSeason: false,
    games: [], userPicks: [], hasOdds: true, requiredPicks: 4, weekLabel: 'Week 3',
    ...overrides,
  };
}

function makeAdapter(loadCurrentGames: SportAdapter['loadCurrentGames']): SportAdapter {
  return {
    sport: 'nfl',
    pollIntervalMs: 0,
    weekSelectorConfig: { minSeason: 2020 },
    loadCurrentGames,
  } as unknown as SportAdapter;
}

const renderWithClient = (adapter: SportAdapter, client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: Infinity } } })) => {
  return render(
    <MemoryRouter>
      <QueryClientProvider client={client}>
        <PicksIsland adapter={adapter} />
      </QueryClientProvider>
    </MemoryRouter>,
  );
};

describe('PicksIsland', () => {
  beforeEach(() => {
    sessionState.availableLeagues = [];
    sessionState.leaguesLoaded = true;
    mockedGetLeagueJuice.mockReset();
    mockLeagueJuiceEmpty(mockedGetLeagueJuice);
  });

  it('renders nothing when the user has no leagues', () => {
    sessionState.availableLeagues = [];
    const { container } = renderWithClient(makeAdapter(vi.fn()));
    expect(container.firstChild).toBeNull();
  });

  it('shows no picks yet with the required count when the league has none', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({ userPicks: [] })));
    renderWithClient(adapter);

    // "Demo League" renders in every state (including the initial "Loading…" one), so waiting on
    // it alone isn't enough to know the query has resolved — wait on the actual final content.
    await screen.findByText(/no picks yet — 4 needed/i);
  });

  it('shows picked team chips and a remaining-count chip', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      userPicks: [
        { gameId: 'g1', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
        { gameId: 'g2', team: 'DAL', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
      ],
    })));
    renderWithClient(adapter);

    await screen.findByText('BUF');
    expect(screen.getByText('DAL')).toBeInTheDocument();
    expect(screen.getByText(/2 more needed/i)).toBeInTheDocument();
  });

  // A "BUF O" label didn't fit four across on a phone and showed as "BU…": the bubble carries just
  // the team, and the line under it says which bet it is.
  it('labels an Over/Under bubble with just the team, its line telling it apart from a spread pick', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 2,
      games: [makeGame({ homeSpread: -3, overThreshold: 45 })],
      userPicks: [
        { gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Over', userId: 'user-1', userName: 'Alice' },
        { gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
      ],
    })));
    renderWithClient(adapter);

    expect(await screen.findByTestId('pick-line-BUF-Over')).toHaveTextContent('▲ 45');
    expect(screen.getByTestId('pick-line-BUF-Spread')).toHaveTextContent('-3');
    expect(screen.getAllByText('BUF')).toHaveLength(2);
    expect(screen.queryByText('BUF O')).not.toBeInTheDocument();
  });

  it("links each bubble to its game on the Scores page, an Over/Under pick by the team it's on", async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 2,
      userPicks: [
        { gameId: 'g1', team: 'MIA', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
        { gameId: 'g2', team: 'BUF', pickType: 'Over', userId: 'user-1', userName: 'Alice' },
      ],
    })));
    renderWithClient(adapter);

    const mia = (await screen.findByTestId('pick-name-MIA-Spread')).closest('a');
    expect(mia).toHaveAttribute('href', '/scores?team=MIA');
    expect(screen.getByTestId('pick-name-BUF-Over').closest('a')).toHaveAttribute('href', '/scores?team=BUF');
  });

  it('shows a not-released-yet message instead of picks when odds are not posted', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({ hasOdds: false })));
    renderWithClient(adapter);

    await screen.findByText(/spreads not released yet/i);
  });

  it('shows one summary per league when the user is in multiple', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League'), makeLeague(2, 'Friends League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({ userPicks: [] })));
    renderWithClient(adapter);

    await screen.findByText('Demo League');
    expect(screen.getByText('Friends League')).toBeInTheDocument();
  });

  // Win/loss + locked indicators (frizat: reuses GameView.homeCovers/awayCovers/overWins/
  // underWins — already computed by the adapter via gameHelpers.ts's shared cover functions —
  // and gameHelpers.ts's isGameLocked, rather than recomputing anything here).
  function makeGame(overrides: Partial<GameView> = {}): GameView {
    return {
      id: 'BUFvsMIA', homeTeam: 'BUF', awayTeam: 'MIA',
      homeSpread: -3, awaySpread: 3, overThreshold: 45, underThreshold: 45,
      homeScore: null, awayScore: null,
      gameStatus: 'scheduled', gameTime: new Date(Date.now() + 3600_000).toISOString(),
      ...overrides,
    };
  }

  it('shows a check icon on a picked team once its game is won', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      games: [makeGame({ gameStatus: 'final', homeCovers: true, awayCovers: false })],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    const { container } = renderWithClient(adapter);

    await screen.findByText('BUF');
    expect(screen.getByTestId('pick-name-BUF-Spread').querySelector('[data-testid="CheckIcon"]')).toBeInTheDocument();
    expect(container.querySelector('.MuiChip-colorSuccess')).toBeInTheDocument();
  });

  // Option A: each pick is one bubble — the team on top with its result/lock icon before it, its
  // line under it inside the same bubble — so nothing hangs outside it and nothing overflows.
  it('shows the line inside the bubble, under the team name', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 1,
      games: [makeGame({ homeSpread: -3 })],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    const { container } = renderWithClient(adapter);

    const line = await screen.findByTestId('pick-line-BUF-Spread');
    const bubble = container.querySelector('.MuiChip-root')!;
    expect(bubble).toContainElement(line);
    expect(bubble).toContainElement(screen.getByText('BUF'));
    // Team name first, its line after it.
    expect(screen.getByText('BUF').compareDocumentPosition(line) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('shows the result icon inside the bubble, with the team name', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 1,
      games: [makeGame({ gameStatus: 'final', homeCovers: true, awayCovers: false })],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    const { container } = renderWithClient(adapter);

    const name = await screen.findByTestId('pick-name-BUF-Spread');
    expect(name).toHaveTextContent('BUF');
    expect(name.querySelector('[data-testid="CheckIcon"]')).toBeInTheDocument();
    expect(container.querySelector('.MuiChip-root')).toContainElement(name);
  });


  it('shows a close icon on a picked team once its game is lost', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      games: [makeGame({ gameStatus: 'final', homeCovers: false, awayCovers: true })],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    const { container } = renderWithClient(adapter);

    await screen.findByText('BUF');
    expect(screen.getByTestId('pick-name-BUF-Spread').querySelector('[data-testid="CloseIcon"]')).toBeInTheDocument();
    expect(container.querySelector('.MuiChip-colorError')).toBeInTheDocument();
  });

  it('shows a lock icon, not a win/loss icon, on a picked team once kicked off but not yet decided', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      // Kickoff already passed (gameTime in the past) but ESPN's status hasn't caught up yet —
      // the exact gap isGameLocked's time-based fallback exists for.
      games: [makeGame({ gameStatus: 'scheduled', gameTime: new Date(Date.now() - 3600_000).toISOString() })],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    const { container } = renderWithClient(adapter);

    await screen.findByText('BUF');
    expect(container.querySelector('[data-testid="LockIcon"]')).toBeInTheDocument();
    expect(container.querySelector('[data-testid="CheckIcon"]')).not.toBeInTheDocument();
    expect(container.querySelector('[data-testid="CloseIcon"]')).not.toBeInTheDocument();
  });

  it('shows no icon on a picked team whose game has not started yet', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      games: [makeGame()],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    const { container } = renderWithClient(adapter);

    await screen.findByText('BUF');
    expect(container.querySelector('[data-testid="LockIcon"]')).not.toBeInTheDocument();
    expect(container.querySelector('[data-testid="CheckIcon"]')).not.toBeInTheDocument();
    expect(container.querySelector('[data-testid="CloseIcon"]')).not.toBeInTheDocument();
  });

  it('resolves an Over/Under pick result from the game it references, not a plain spread cover', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 1,
      games: [makeGame({ gameStatus: 'final', homeCovers: false, awayCovers: true, overWins: true, underWins: false })],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Over', userId: 'user-1', userName: 'Alice' }],
    })));
    const { container } = renderWithClient(adapter);

    await screen.findByTestId('pick-line-BUF-Over');
    expect(container.querySelector('[data-testid="CheckIcon"]')).toBeInTheDocument();
  });

  it("shows each pick's teased line under its bubble", async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 2,
      games: [makeGame({ homeSpread: 6.5, awaySpread: 16.5 })],
      userPicks: [
        { gameId: 'BUFvsMIA', team: 'MIA', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
        { gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
      ],
    })));
    renderWithClient(adapter);

    expect(await screen.findByTestId('pick-line-MIA-Spread')).toHaveTextContent('+16.5');
    expect(screen.getByTestId('pick-line-BUF-Spread')).toHaveTextContent('+6.5');
  });

  it("shows an Over/Under pick's own total under its bubble", async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 2,
      games: [makeGame({ overThreshold: 37.5, underThreshold: 57.5 })],
      userPicks: [
        { gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Over', userId: 'user-1', userName: 'Alice' },
        { gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Under', userId: 'user-1', userName: 'Alice' },
      ],
    })));
    renderWithClient(adapter);

    expect(await screen.findByTestId('pick-line-BUF-Over')).toHaveTextContent('▲ 37.5');
    expect(screen.getByTestId('pick-line-BUF-Under')).toHaveTextContent('▼ 57.5');
    // The arrows are read out as words, not "black up-pointing triangle": the arrow text is hidden
    // from screen readers (aria-label on a plain span is ignored by VoiceOver) and real text says it.
    for (const [type, shown, spoken] of [['Over', '▲ 37.5', 'Over 37.5'], ['Under', '▼ 57.5', 'Under 57.5']]) {
      const line = screen.getByTestId(`pick-line-BUF-${type}`);
      expect(within(line).getByText(shown)).toHaveAttribute('aria-hidden', 'true');
      expect(within(line).getByText(spoken)).not.toHaveAttribute('aria-hidden');
    }
  });

  it("shows no line under a pick whose game isn't in the loaded week", async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 1,
      userPicks: [{ gameId: 'missing', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    renderWithClient(adapter);

    await screen.findByText('BUF');
    expect(screen.queryByTestId('pick-line-BUF-Spread')).not.toBeInTheDocument();
  });

  // PicksPage renders the island only after its own live query (same key) has resolved, so the
  // island mounts onto fresh data. Refetching it there doubled every Picks cold load — the whole
  // current-week chain (week → scores/picks/odds → spreads) ran a second time. PicksPage's own
  // poll/SSE/focus refetches keep the shared entry live; the island only reads it.
  it('does not refetch current-week data that was just loaded under the shared key', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const loadCurrentGames = vi.fn().mockResolvedValue(makeLoadedWeek({ userPicks: [] }));
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: Infinity } } });
    client.setQueryData(['nfl', 'picks', 1, 'user-1', null], makeLoadedWeek({ userPicks: [] }));

    renderWithClient(makeAdapter(loadCurrentGames), client);

    await screen.findByText(/no picks yet — 4 needed/i);
    expect(loadCurrentGames).not.toHaveBeenCalled();
  });
});
