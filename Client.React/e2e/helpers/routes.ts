import type { Page } from '@playwright/test';
import type { UserInfo } from '../../src/types/auth';
import type { NflPickDto } from '../../src/types/picks';
import type { LeagueUserMappingDto } from '../../src/types/league';
import type { LeaderboardDto } from '../../src/types/leaderboard';
import { createCurrentWeek, createNflSeasonWeeks, createScores, createSpreadResponse } from '../../src/test/fixtures';
import { pickCountsFromPicks } from './pickCounts';

const mockInviteLink = () => ({
  token: 'mocktokenabcdef1234567890abcdef12',
  leagueId: 99,
  leagueName: 'Test League',
  expiresAt: new Date(Date.now() + 86400000).toISOString(),
});

export const TEST_USER: UserInfo = {
  userId: 'test-user-id-001',
  name: 'TestUser',
  claims: [
    { type: 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier', value: 'test-user-id-001' },
    { type: 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name', value: 'TestUser' },
  ],
};

export const ADMIN_USER: UserInfo = {
  userId: 'admin-user-id-001',
  name: 'AdminUser',
  claims: [
    { type: 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier', value: 'admin-user-id-001' },
    { type: 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name', value: 'AdminUser' },
    { type: 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role', value: 'Administrator' },
  ],
};

/** A regular (non-admin) authenticated user who does not own any leagues. */
export const NON_OWNER_USER: UserInfo = {
  userId: 'non-owner-user-id-001',
  name: 'NonOwnerUser',
  claims: [
    { type: 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier', value: 'non-owner-user-id-001' },
    { type: 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name', value: 'NonOwnerUser' },
  ],
};

const TEST_LEAGUE_ID = 1;
const TEST_SEASON = 2024;
const TEST_WEEK = 2;

export interface SetupRoutesOptions {
  /** User's own picks (for picks page) */
  userPicks?: NflPickDto[];
  /** All league picks (for scores page) */
  leaguePicks?: NflPickDto[];
  /** Leaderboard rows (for leaderboard page) */
  leaderboard?: LeaderboardDto[];
  isPostSeason?: boolean;
  week?: number;
  season?: number;
  /**
   * Whether games are already started in the ESPN scores response.
   * - false (default): games are in the future — Pick buttons are enabled
   * - true: games are finished — score badges become visible
   */
  gameStarted?: boolean;
  /** Override the authenticated user returned by /api/auth/me (default: TEST_USER) */
  authUser?: UserInfo;
  /** Devices that get this sport's push alerts (default 0: never opted in, so no banner) */
  pushDeviceCount?: number;
}

/**
 * Installs a single catch-all route interceptor for all /api/ requests.
 * Using a single handler avoids Playwright's route ordering/precedence issues
 * and makes it easy to route based on URL + method without confusion.
 */
export async function setupRoutes(page: Page, options: SetupRoutesOptions = {}): Promise<void> {
  const {
    userPicks = [],
    leaguePicks = [],
    leaderboard = [],
    isPostSeason = false,
    week = TEST_WEEK,
    season = TEST_SEASON,
    gameStarted = false,
    authUser = TEST_USER,
    pushDeviceCount = 0,
  } = options;

  const bufSpread = createSpreadResponse('BUF', -3.5, 48.5, 48.5);
  const miaSpread = createSpreadResponse('MIA', 3.5, 48.5, 48.5);
  const dalSpread = createSpreadResponse('DAL', -6.5, 51.0, 51.0);
  const nygSpread = createSpreadResponse('NYG', 6.5, 51.0, 51.0);

  const league: LeagueUserMappingDto = {
    id: 1,
    leagueId: TEST_LEAGUE_ID,
    userId: authUser.userId,  // use the actual logged-in user's ID
    userName: authUser.name,
    leagueName: 'Test League',
    leagueOwnerUserId: authUser.userId,
    leagueType: 0,            // 0 = NFL — satisfies hasNflAccess check
    dateCreated: new Date().toISOString(),
  };

  const scoresData = createScores({ week, seasonYear: season, postSeason: isPostSeason, gameStarted });

  await page.route('**/*', (route) => {
    const url = route.request().url();
    const method = route.request().method();

    // Only intercept /api/ requests — let all other requests (JS, CSS, HTML) pass through
    if (!url.includes('/api/')) {
      void route.continue();
      return;
    }

    // ── Auth ────────────────────────────────────────────────────────────────
    if (url.includes('/api/auth/me') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(authUser) });
      return;
    }

    // ── Auth logout/login — let fail gracefully (not needed in happy path tests) ──
    if (url.includes('/api/auth/')) {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({}) });
      return;
    }

    // ── Notifications settings (frizat-tgk Phase 1) ─────────────────────────
    if (url.includes('/api/notifications/preferences') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          notifyMineBloodyDuringGame: false,
          notifyMineBloodyAtFinal: false,
          notifyMineCoveringDuringGame: false,
          notifyMineCoveringAtFinal: false,
          notifyOthersBloodyDuringGame: false,
          notifyOthersBloodyAtFinal: false,
          notifyOthersCoveringDuringGame: false,
          notifyOthersCoveringAtFinal: false,
          notifyWeekResult: false,
          notifySpreadsPosted: false,
        }),
      });
      return;
    }

    if (url.includes('/api/notifications/preferences') && method === 'PUT') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: route.request().postData() ?? '{}' });
      return;
    }

    if (url.includes('/api/notifications/devices') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ count: pushDeviceCount }) });
      return;
    }

    if (url.includes('/api/notifications/vapid-public-key') && method === 'GET') {
      void route.fulfill({ status: 404 });
      return;
    }

    // ── League user mappings ─────────────────────────────────────────────────
    if (url.includes('/api/league/user-mappings/by-user/') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify([league]) });
      return;
    }

    // ── POST /api/league/picks — submit picks ───────────────────────────────
    // Must check before the broad picks GET handler below.
    if (url.match(/\/api\/league\/picks$/) && method === 'POST') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(1) });
      return;
    }

    // ── DELETE /api/league/picks/mine — self-service unselect (frizat-immediate-pick-toggle) ──
    if (url.match(/\/api\/league\/picks\/mine$/) && method === 'DELETE') {
      void route.fulfill({ status: 204 });
      return;
    }

    // ── POST /api/league/*/odds/*/*/calculate-batch — scores page ───────────
    if (url.includes('/api/league/') && url.includes('/odds/') && url.includes('/calculate-batch') && method === 'POST') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          results: {
            BUF: { ...bufSpread, isWinner: false, isOverWinner: false, isUnderWinner: false },
            MIA: { ...miaSpread, isWinner: false, isOverWinner: false, isUnderWinner: false },
            DAL: { ...dalSpread, isWinner: false, isOverWinner: false, isUnderWinner: false },
            NYG: { ...nygSpread, isWinner: false, isOverWinner: false, isUnderWinner: false },
          },
        }),
      });
      return;
    }

    // ── POST /api/league/*/odds/*/* — picks page spread batch ───────────────
    if (url.includes('/api/league/') && url.includes('/odds/') && method === 'POST') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          responses: { BUF: bufSpread, MIA: miaSpread, DAL: dalSpread, NYG: nygSpread },
        }),
      });
      return;
    }

    // ── User-specific picks: GET /api/league/<id>/picks/<s>/<w>/user/<uid> ──
    if (url.includes('/api/league/') && url.includes('/picks/') && url.includes('/user/') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(userPicks) });
      return;
    }

    // ── Submitted pick counts: GET /api/league/<id>/pick-counts/<season>/<week> (frizat-xbq) ──
    // Counts, not picks — derived from leaguePicks. See MemberPickCountDto.
    if (url.match(/\/api\/league\/\d+\/pick-counts\/\d+\/\d+$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(pickCountsFromPicks(leaguePicks)) });
      return;
    }

    // ── League picks: GET /api/league/<id>/picks/<season>/<week> ───────────
    if (url.includes('/api/league/') && url.includes('/picks/') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(leaguePicks) });
      return;
    }

    // ── ESPN live-stream (SSE) — return empty body so EventSource doesn't hang ─
    if (url.includes('/api/espn/live-stream') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'text/event-stream', body: '' });
      return;
    }

    // ── CFB live-stream (SSE) — same role as espn/live-stream for NFL ───────
    if (url.includes('/api/cfb/live-stream') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'text/event-stream', body: '' });
      return;
    }

    // ── Live-game situation overlay (Scores page) — no game is live in the fixtures. Previously
    // unmocked, so it fell through to the dev-server proxy and failed with ECONNREFUSED.
    if ((url.includes('/api/espn/livegames') || url.includes('/api/espn/cfb/livegames')) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: '[]' });
      return;
    }

    // ── NFL current-week (control table) — nflAdapter.ts resolves this FIRST for the current-
    // week path, then fetches that exact week via /api/espn/scores/nfl-week/ below. Must match
    // scoresData's week/season/isPostSeason or the two responses disagree.
    // ── NFL season-weeks — a past week's pick count comes from its control-table row (frizat-d47).
    if (url.match(/\/api\/league\/season-weeks\/\d+$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(createNflSeasonWeeks()) });
      return;
    }

    if (url.includes('/api/league/current-week') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(createCurrentWeek(week, isPostSeason, season)) });
      return;
    }

    // ── ESPN scores/nfl-week — our own (season, nflWeek), historical + current (frizat-3nv) ──
    if (url.includes('/api/espn/scores/nfl-week/') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(scoresData) });
      return;
    }

    // ── ESPN scores — current week ─────────────────────────────────────────
    if (url.includes('/api/espn/scores') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(scoresData) });
      return;
    }

    // ── CFB scores/slate/{id} — specific (typically non-current) slate ──────
    if (url.includes('/api/espn/cfb/scores/slate/') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(scoresData) });
      return;
    }

    // ── CFB scores — cached current slate ────────────────────────────────────
    if (url.includes('/api/espn/cfb/scores') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(scoresData) });
      return;
    }

    // ── Jerseys ────────────────────────────────────────────────────────────
    if (url.includes('/api/jerseys/') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({}) });
      return;
    }

    // ── Leaderboard ────────────────────────────────────────────────────────
    if (url.includes('/api/leaderboard/') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(leaderboard) });
      return;
    }

    // ── Misc league endpoints ──────────────────────────────────────────────
    if (url.includes('/api/league/leagues') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([{ leagueId: TEST_LEAGUE_ID, leagueName: 'Test League' }]),
      });
      return;
    }

    // ── Admin: users list ──────────────────────────────────────────────────
    if (url.includes('/api/league/users') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([
          { id: 'u1', userName: 'alice', email: 'alice@example.com', emailConfirmed: true, isAdmin: false },
          { id: 'u2', userName: 'bob', email: 'bob@example.com', emailConfirmed: false, isAdmin: false },
        ]),
      });
      return;
    }

    // ── Admin: confirm email / assign role / delete user ───────────────────
    if (
      (url.includes('/api/auth/admin-confirm-email/') ||
        url.includes('/api/auth/assign-user-role') ||
        url.includes('/api/auth/delete-user/')) &&
      (method === 'GET' || method === 'POST')
    ) {
      void route.fulfill({ status: 200, contentType: 'application/json', body: 'true' });
      return;
    }

    // ── Admin: invitations ─────────────────────────────────────────────────
    if (url.includes('/api/invitations/all') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([
          {
            id: 1,
            invitationCode: 'code-abc123',
            email: 'invite@example.com',
            invitedByUserId: 'admin-user-id-001',
            invitedByUserName: 'AdminUser',
            createdAt: new Date().toISOString(),
            expiresAt: null,
            isUsed: false,
            usedAt: null,
            registeredUserId: null,
            registeredUserName: null,
            isExpired: false,
            isValid: true,
          },
        ]),
      });
      return;
    }

    if (url.includes('/api/invitations') && (method === 'POST' || method === 'DELETE')) {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({}) });
      return;
    }

    // ── Admin: job manager ─────────────────────────────────────────────────
    if (url.includes('/api/jobmanager/get-jobs') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([
          {
            jobName: 'NflScoresJob',
            description: 'Refreshes NFL scores',
            status: 'Idle',
            nextRun: null,
            lastRun: null,
            lastStartedUtc: null,
            runCount: 0,
            lastMessage: null,
            category: 'NFL Scores',
            isDynamic: false,
            sport: 'NFL',
          },
          {
            jobName: 'Juice Reminder 6-2026',
            description: 'Remind league 6 owner to configure Juice for season 2026',
            status: 'Idle',
            nextRun: null,
            lastRun: null,
            lastStartedUtc: null,
            runCount: 0,
            lastMessage: null,
            category: 'Juice',
            isDynamic: true,
            leagueId: 6,
            sport: 'NFL',
          },
        ]),
      });
      return;
    }

    if (url.includes('/api/jobmanager/') && method === 'POST') {
      void route.fulfill({ status: 200 });
      return;
    }

    // ── Admin: league management (existing endpoints cover most; add extras) ─
    if (url.includes('/api/league/juice/') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([]),
      });
      return;
    }

    if (url.includes('/api/league/exists') && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: 'false' });
      return;
    }

    // ── Commissioner portal ────────────────────────────────────────────────
    if (url.includes('/api/league/my-leagues') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify(
          authUser.userId === TEST_USER.userId
            ? [{ id: TEST_LEAGUE_ID, leagueName: 'Test League', leagueType: 'Nfl', ownerUserId: authUser.userId, dateCreated: new Date().toISOString() }]
            : []
        ),
      });
      return;
    }

    if (url.includes('/api/league/all-leagues-cost') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([
          { leagueId: TEST_LEAGUE_ID, leagueName: 'Test League', ownerUserName: 'commish', leagueType: 'Nfl', memberCount: 12, cost: 120 },
        ]),
      });
      return;
    }

    if (url.includes('/api/league/all-leagues') && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([
          { id: TEST_LEAGUE_ID, leagueName: 'Test League', leagueType: 'Nfl', ownerUserId: authUser.userId, dateCreated: new Date().toISOString() },
        ]),
      });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/cost$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ memberCount: 5, cost: 100 }) });
      return;
    }

    const mockJuiceMapping = { id: 1, leagueId: TEST_LEAGUE_ID, season: TEST_SEASON, juice: 13, juiceDivisional: 10, juiceConference: 6, weeklyCost: 5 };
    // useLeagueMinSeason (Picks/Scores/Leaderboard season selectors) reads this same list
    // endpoint and floors the selector at the earliest season returned — include one matching
    // nflAdapter's own sport-wide default (2020) so existing e2e specs that navigate a few
    // seasons back keep working, on top of the single current-season mapping other tests assert
    // on (leaguePortal.spec.ts's juice-values test).
    const mockJuiceMappingHistory = [mockJuiceMapping, { ...mockJuiceMapping, id: 0, season: 2020 }];

    if (url.match(/\/api\/league\/\d+\/juice$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(mockJuiceMappingHistory) });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/juice\/\d+$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(mockJuiceMapping) });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/juice\//) && (method === 'PUT' || method === 'POST')) {
      void route.fulfill({ status: 204 });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/members\//) && method === 'DELETE') {
      void route.fulfill({ status: 204 });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/invite$/) && method === 'POST') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({}) });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/invite-link$/) && method === 'GET') {
      void route.fulfill({ status: 404 });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/invite-link$/) && method === 'POST') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(mockInviteLink()) });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/invite-link$/) && method === 'DELETE') {
      void route.fulfill({ status: 204 });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/invitations$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify([]) });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/membership-invites$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify([]) });
      return;
    }

    if (url.match(/\/api\/league\/membership-invites\/mine$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify([]) });
      return;
    }

    if (url.match(/\/api\/league\/membership-invites\/\d+\/(accept|decline)$/) && method === 'POST') {
      void route.fulfill({ status: 204 });
      return;
    }

    if (url.match(/\/api\/league\/membership-invites\/\d+$/) && method === 'DELETE') {
      void route.fulfill({ status: 204 });
      return;
    }

    if (url.match(/\/api\/league\/join\/[^/]+$/) && method === 'GET') {
      void route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(mockInviteLink()) });
      return;
    }

    if (url.match(/\/api\/league\/join\/[^/]+$/) && method === 'POST') {
      void route.fulfill({ status: 204 });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/owner\//) && method === 'PUT') {
      void route.fulfill({ status: 204 });
      return;
    }

    if (url.includes('/api/league/create') && method === 'POST') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({ id: 999, leagueName: 'New League', leagueType: 'Nfl', ownerUserId: authUser.userId, dateCreated: new Date().toISOString() }),
      });
      return;
    }

    if (url.includes('/api/league/league-user-mapping') && method === 'POST') {
      void route.fulfill({ status: 200 });
      return;
    }

    if (url.match(/\/api\/league\/\d+\/users$/) && method === 'GET') {
      void route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify([
          { id: 'u1', leagueId: TEST_LEAGUE_ID, userId: authUser.userId, userName: authUser.name, leagueName: 'Test League', leagueOwnerUserId: authUser.userId, leagueType: 0, dateCreated: new Date().toISOString() },
        ]),
      });
      return;
    }

    // Pass through anything else (shouldn't happen in happy path)
    void route.continue();
  });
}
