import { render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { vi } from 'vitest';
import PicksIsland from '../components/PicksIsland';
import type { SportAdapter, LoadedWeek, GameView } from '../services/sportAdapter';
import type { LeagueUserMappingDto } from '../types/league';
import { mockLeagueJuiceEmpty } from '../test/fixtures';
import { createTheme } from '@mui/material/styles';

const toRgb = (hex: string) => {
  const n = parseInt(hex.slice(1), 16);
  return `rgb(${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255})`;
};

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
    <QueryClientProvider client={client}>
      <PicksIsland adapter={adapter} />
    </QueryClientProvider>,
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

    expect(await screen.findByTestId('pick-line-BUF-Over')).toHaveTextContent('O 45');
    expect(screen.getByTestId('pick-line-BUF-Spread')).toHaveTextContent('-3');
    expect(screen.getAllByText('BUF')).toHaveLength(2);
    expect(screen.queryByText('BUF O')).not.toBeInTheDocument();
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
    expect(screen.getByTestId('pick-line-BUF-Spread').querySelector('[data-testid="CheckIcon"]')).toBeInTheDocument();
    expect(container.querySelector('.MuiChip-colorSuccess')).toBeInTheDocument();
  });

  // The line under a decided pick wears its result, matching its icon: the theme's success color
  // for a win, error for a loss (style guide semantics); grey until then.
  it("colors a decided pick's line like its result: green when won, red when lost", async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 2,
      games: [makeGame({ gameStatus: 'final', homeCovers: true, awayCovers: false })],
      userPicks: [
        { gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
        { gameId: 'BUFvsMIA', team: 'MIA', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
      ],
    })));
    renderWithClient(adapter);

    const { palette } = createTheme();
    const won = await screen.findByTestId('pick-line-BUF-Spread');
    expect(getComputedStyle(won).color).toBe(toRgb(palette.success.main));
    expect(getComputedStyle(screen.getByTestId('pick-line-MIA-Spread')).color).toBe(toRgb(palette.error.main));
  });

  // The line under a bubble carries its result in color alone — no outline around it.
  it("shows each pick's line without a border around it", async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 1,
      games: [makeGame({ gameStatus: 'final', homeCovers: true, awayCovers: false })],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    renderWithClient(adapter);

    const line = getComputedStyle(await screen.findByTestId('pick-line-BUF-Spread'));
    expect(['', 'none']).toContain(line.borderTopStyle);
  });

  // The number under a bubble is never wider than the team name above it: measured in the
  // browser, a line that's wider at full size is shrunk until it fits.
  describe('fitting the line under its team name', () => {
    // jsdom lays nothing out: give the team name and the line real widths. The line's width
    // scales with its font size, as text does.
    const LABEL_PX = 30;
    const LINE_PX_AT_11 = 40;
    let widthSpy: ReturnType<typeof vi.spyOn>;
    beforeEach(() => {
      widthSpy = vi.spyOn(HTMLElement.prototype, 'offsetWidth', 'get').mockImplementation(function (this: HTMLElement) {
        if (this.dataset.fit === 'label') return LABEL_PX;
        if (this.dataset.fit === 'line') return LINE_PX_AT_11 * parseFloat(this.style.fontSize || '11') / 11;
        return 0;
      });
    });
    afterEach(() => widthSpy.mockRestore());

    it('shrinks a line wider than its team name until it fits', async () => {
      sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
      const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
        requiredPicks: 1,
        games: [makeGame({ overThreshold: 48.5 })],
        userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Over', userId: 'user-1', userName: 'Alice' }],
      })));
      renderWithClient(adapter);

      const line = await screen.findByText('O 48.5');
      // 11px * 30 / 40 = 8.25px — exactly the team name's width.
      await waitFor(() => expect(line.style.fontSize).toBe('8.25px'));
    });
  });

  // An icon inside the bubble ate the room its team name needed ("M…"): result and lock icons sit
  // beside the line under it, never in the bubble.
  it('keeps result and lock icons out of the bubble so its team name has the room', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      requiredPicks: 2,
      games: [
        makeGame({ gameStatus: 'final', homeCovers: true, awayCovers: false }),
        makeGame({ id: 'DALvsNYG', homeTeam: 'DAL', awayTeam: 'NYG', gameStatus: 'scheduled', gameTime: new Date(Date.now() - 3600_000).toISOString() }),
      ],
      userPicks: [
        { gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
        { gameId: 'DALvsNYG', team: 'DAL', pickType: 'Spread', userId: 'user-1', userName: 'Alice' },
      ],
    })));
    const { container } = renderWithClient(adapter);

    await screen.findByText('BUF');
    expect(container.querySelector('[data-testid="CheckIcon"]')).toBeInTheDocument();
    expect(container.querySelector('[data-testid="LockIcon"]')).toBeInTheDocument();
    expect(container.querySelector('.MuiChip-root svg')).not.toBeInTheDocument();
  });

  it('shows a close icon on a picked team once its game is lost', async () => {
    sessionState.availableLeagues = [makeLeague(1, 'Demo League')];
    const adapter = makeAdapter(vi.fn().mockResolvedValue(makeLoadedWeek({
      games: [makeGame({ gameStatus: 'final', homeCovers: false, awayCovers: true })],
      userPicks: [{ gameId: 'BUFvsMIA', team: 'BUF', pickType: 'Spread', userId: 'user-1', userName: 'Alice' }],
    })));
    const { container } = renderWithClient(adapter);

    await screen.findByText('BUF');
    expect(screen.getByTestId('pick-line-BUF-Spread').querySelector('[data-testid="CloseIcon"]')).toBeInTheDocument();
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

    expect(await screen.findByTestId('pick-line-BUF-Over')).toHaveTextContent('O 37.5');
    expect(screen.getByTestId('pick-line-BUF-Under')).toHaveTextContent('U 57.5');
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
