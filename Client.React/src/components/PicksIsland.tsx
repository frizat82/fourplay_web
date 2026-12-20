import { useMemo } from 'react';
import { Box, Chip, Paper, Stack, Typography } from '@mui/material';
import CheckIcon from '@mui/icons-material/Check';
import CloseIcon from '@mui/icons-material/Close';
import LockIcon from '@mui/icons-material/Lock';
import { useQuery } from '@tanstack/react-query';
import { Link as RouterLink } from 'react-router-dom';
import { useSession } from '../services/session';
import { useAuth } from '../services/auth';
import { useLeagueStartWeek } from '../utils/useLeagueStartWeek';
import { isGameLocked, isWeekExcludedFromSeason, pickCovers, pickLine } from '../utils/gameHelpers';
import { picksQueryKey, type SportAdapter, type GameView, type PickView } from '../services/sportAdapter';

interface PicksIslandProps {
  adapter: SportAdapter;
}

/**
 * "Quick view" of the current week's picks — which teams are picked, each with the teased line it's
 * graded against, and how many more are needed. Shared by PicksPage (implicitly, via the identical
 * query key below) and the home page: both read the exact same React Query cache entry per league,
 * so opening this on the home page costs no extra request once PicksPage has already loaded, and
 * vice versa.
 */
export default function PicksIsland({ adapter }: PicksIslandProps) {
  const { availableLeagues, leaguesLoaded } = useSession();
  const { user } = useAuth();

  if (!leaguesLoaded || !user?.userId || availableLeagues.length === 0) return null;

  return (
    <Paper data-testid="picks-island" elevation={3} sx={{ p: { xs: 2, sm: 3 }, borderRadius: 2 }}>
      <Typography variant="h6" fontWeight={700} sx={{ mb: 2 }}>Your Picks</Typography>
      <Stack spacing={2} divider={<Box sx={{ borderBottom: '1px solid', borderColor: 'divider' }} />}>
        {availableLeagues.map(league => (
          <LeaguePicksSummary
            key={league.leagueId}
            adapter={adapter}
            leagueId={league.leagueId}
            leagueName={league.leagueName ?? 'League'}
            userId={user.userId}
          />
        ))}
      </Stack>
    </Paper>
  );
}

interface LeaguePicksSummaryProps {
  adapter: SportAdapter;
  leagueId: number;
  leagueName: string;
  userId: string;
}

function LeaguePicksSummary({ adapter, leagueId, leagueName, userId }: LeaguePicksSummaryProps) {
  // Same cache entry as PicksPage's live current-week query (weekState: null), so the two never
  // show conflicting in-flight state for the same league.
  const { data } = useQuery({
    queryKey: picksQueryKey(adapter.sport, leagueId, userId, null),
    queryFn: () => adapter.loadCurrentGames(leagueId, userId),
    // Read-mostly consumer: on PicksPage the island mounts only after the page's own live query
    // (same key) has resolved, and a staleTime of 0 made it refetch that just-loaded week — the
    // whole current-week request chain ran twice on every Picks cold load. PicksPage's poll/SSE/
    // focus refetches keep the entry live; on the home page this still loads on first visit.
    staleTime: 30_000,
  });
  const startWeek = useLeagueStartWeek(leagueId, data?.season ?? new Date().getFullYear());
  const gameById = useMemo(() => new Map((data?.games ?? []).map(g => [g.id, g])), [data?.games]);

  if (!data) {
    return (
      <Box>
        <Typography variant="body1" fontWeight={500}>{leagueName}</Typography>
        <Typography variant="body2" color="text.secondary">Loading…</Typography>
      </Box>
    );
  }

  const weekLabel = data.weekLabel;

  if (!data.hasOdds) {
    return (
      <Box>
        <Typography variant="body1" fontWeight={500}>{leagueName}</Typography>
        <Typography variant="body2" color="text.secondary">{weekLabel ? `${weekLabel} — ` : ''}spreads not released yet</Typography>
      </Box>
    );
  }

  if (isWeekExcludedFromSeason(data.week, startWeek)) {
    return (
      <Box>
        <Typography variant="body1" fontWeight={500}>{leagueName}</Typography>
        <Typography variant="body2" color="text.secondary">Picks open at Week {startWeek}</Typography>
      </Box>
    );
  }

  const remaining = data.requiredPicks - data.userPicks.length;

  return (
    <Box>
      <Stack direction="row" justifyContent="space-between" alignItems="baseline">
        <Typography variant="body1" fontWeight={500}>{leagueName}</Typography>
        <Typography variant="caption" color="text.secondary">{weekLabel}</Typography>
      </Stack>
      {data.userPicks.length === 0 ? (
        <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>
          No picks yet — {data.requiredPicks} needed
        </Typography>
      ) : (
        <>
          {/* Fixed column count (= requiredPicks, never more than 4 per pick-rules) instead of a
              wrapping flex row — a wrapping row of variable-width Chips broke onto two lines on a
              mobile viewport once labels + icons + gaps exceeded the available width. Equal-width
              grid columns guarantee every pick fits across in one row on any screen size; the
              "N more needed" count moves to its own line below since its text is far longer than a
              team code and would force a column wide enough to cramp the others. */}
          <Box
            sx={{
              display: 'grid',
              gridTemplateColumns: `repeat(${data.requiredPicks}, 1fr)`,
              gap: 0.75,
              mt: 0.75,
            }}
          >
            {data.userPicks.map(pick => (
              <PickChip key={`${pick.team}-${pick.pickType}`} pick={pick} game={gameById.get(pick.gameId)} />
            ))}
          </Box>
          {remaining > 0 && (
            <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 0.75 }}>
              {remaining} more needed
            </Typography>
          )}
        </>
      )}
    </Box>
  );
}

interface PickChipProps {
  pick: PickView;
  game: GameView | undefined;
}

// Each pick is one bubble: the team on top — its state icon before it (check/close once decided,
// a lock once kicked off but undecided) — and its line under it ("+16.5", or an Over/Under pick's
// "▲ 48.5" / "▼ 51", which is what tells it apart from a spread pick on the same team). The bubble's color
// is the result (style guide's pick-state semantics: success = won, error = lost, default
// otherwise — never warning/amber). Keeping everything inside one bubble means nothing hangs
// outside it; the overflow guards truncate the rare row still too wide for its grid column
// instead of ever breaking the one-row layout.
const chipSx = {
  width: '100%',
  height: 'auto',
  borderRadius: '12px',
  py: 0.5,
  '& .MuiChip-label': { px: 0.5, minWidth: 0, width: '100%' },
} as const;

const rowSx = { display: 'block', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', textAlign: 'center' } as const;
// Present for screen readers only (the standard clip pattern): a total's spoken form, "Over 48.5".
const visuallyHidden = { position: 'absolute', width: '1px', height: '1px', p: 0, m: '-1px', overflow: 'hidden', clip: 'rect(0 0 0 0)', whiteSpace: 'nowrap', border: 0 } as const;
const iconSx = { fontSize: 12, mr: '2px', verticalAlign: '-1px' } as const;

function PickChip({ pick, game }: PickChipProps) {
  const result = pickCovers(game, pick.team, pick.pickType);
  const locked = game ? isGameLocked(game) : false;
  const line = pickLine(game, pick.team, pick.pickType);
  const icon = result === true ? <CheckIcon titleAccess="Won" sx={iconSx} />
    : result === false ? <CloseIcon titleAccess="Lost" sx={iconSx} />
    : locked ? <LockIcon titleAccess="Locked" sx={iconSx} />
    : null;
  const color = result === true ? 'success' : result === false ? 'error' : 'default';

  return (
    <Chip
      size="small"
      color={color}
      // Tap a pick to see its game: the Scores page's ?team= deep link (shared with push
      // notifications) scrolls to that game and outlines it. An Over/Under pick's team is its
      // game's home team, so it finds the same game.
      component={RouterLink}
      to={`/scores?team=${encodeURIComponent(pick.team)}`}
      clickable
      sx={chipSx}
      label={
        <>
          <Box component="span" data-testid={`pick-name-${pick.team}-${pick.pickType}`} sx={{ ...rowSx, fontWeight: 700, fontSize: 13, lineHeight: '16px' }}>
            {icon}{pick.team}
          </Box>
          {line && (
            <Box component="span" data-testid={`pick-line-${pick.team}-${pick.pickType}`} sx={{ ...rowSx, fontWeight: 600, fontSize: 12, lineHeight: '14px' }}>
              {line.spoken ? (
                <>
                  <span aria-hidden="true">{line.text}</span>
                  <Box component="span" sx={visuallyHidden}>{line.spoken}</Box>
                </>
              ) : line.text}
            </Box>
          )}
        </>
      }
    />
  );
}
