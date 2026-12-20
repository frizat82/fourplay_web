import { useLayoutEffect, useMemo, useRef, useState } from 'react';
import { Box, Chip, Paper, Stack, Typography } from '@mui/material';
import CheckIcon from '@mui/icons-material/Check';
import CloseIcon from '@mui/icons-material/Close';
import LockIcon from '@mui/icons-material/Lock';
import { useQuery } from '@tanstack/react-query';
import { useSession } from '../services/session';
import { useAuth } from '../services/auth';
import { useLeagueStartWeek } from '../utils/useLeagueStartWeek';
import { isGameLocked, isWeekExcludedFromSeason, pickCovers, pickLine } from '../utils/gameHelpers';
import { fitFontSize } from '../utils/fitFontSize';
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

// The bubble is the team alone, colored by result (style guide's pick-state semantics: success =
// won, error = lost, default otherwise — never warning/amber). Everything else sits on the line
// under it: the line itself ("+16.5", or an Over/Under pick's "O 37.5", which is what tells it apart
// from a spread pick on the same team) and the state icon — check/close once decided, a lock once
// kicked off but undecided. An icon or an "O"/"U" suffix inside the bubble left a four-across row
// no room for the team name on a phone ("M…", "BU…").
// width: '100%' fills its grid column exactly; the label overflow guard truncates the rare label
// that's still too wide instead of ever breaking the one-row layout.
const chipSx = {
  width: '100%',
  '& .MuiChip-label': { overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' },
} as const;

const iconSx = { fontSize: 12, position: 'absolute', right: '100%', top: '50%', transform: 'translateY(-50%)', mr: '2px' } as const;

// The line's size, and the smallest it may shrink to so it's never wider than its team name.
const LINE_FONT_PX = 11;
const LINE_MIN_FONT_PX = 8;

// Shrinks the line's font until it's no wider than the team name above it. Measured in the
// browser (text widths depend on the font), again once the web font has loaded.
function useLineFitsLabel(deps: unknown[]) {
  const labelRef = useRef<HTMLSpanElement>(null);
  const lineRef = useRef<HTMLSpanElement>(null);
  const [fontSize, setFontSize] = useState(LINE_FONT_PX);

  useLayoutEffect(() => {
    let live = true;
    const measure = () => {
      const label = labelRef.current;
      const line = lineRef.current;
      if (!live || !label || !line) return;
      // Width at the base size, from the current width (text width scales with font size).
      const current = parseFloat(line.style.fontSize) || LINE_FONT_PX;
      const widthAtBase = line.offsetWidth * LINE_FONT_PX / current;
      setFontSize(fitFontSize({ base: LINE_FONT_PX, widthAtBase, maxWidth: label.offsetWidth, min: LINE_MIN_FONT_PX }));
    };
    measure();
    void document.fonts?.ready.then(measure);
    return () => { live = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- re-measure only when the texts change
  }, deps);

  return { labelRef, lineRef, fontSize };
}

function PickChip({ pick, game }: PickChipProps) {
  const result = pickCovers(game, pick.team, pick.pickType);
  const locked = game ? isGameLocked(game) : false;
  const line = pickLine(game, pick.team, pick.pickType);
  const icon = result === true ? <CheckIcon color="inherit" titleAccess="Won" sx={iconSx} />
    : result === false ? <CloseIcon color="inherit" titleAccess="Lost" sx={iconSx} />
    : locked ? <LockIcon color="inherit" titleAccess="Locked" sx={iconSx} />
    : null;
  const color = result === true ? 'success' : result === false ? 'error' : 'default';
  // The line and its icon share one color: the result's once decided (full opacity, style guide),
  // grey until then.
  const lineColor = color === 'default' ? 'text.secondary' : `${color}.main`;
  const { labelRef, lineRef, fontSize } = useLineFitsLabel([pick.team, line]);

  return (
    <Box sx={{ minWidth: 0 }}>
      <Chip label={<span ref={labelRef} data-fit="label">{pick.team}</span>} size="small" color={color} sx={chipSx} />
      {(line || icon) && (
        // The number is centered under the team name and never wider than it (shrunk to fit if
        // need be); its icon hangs off its left edge, so the number sits in the same place with
        // or without one. No outline: the result shows in color alone.
        <Box
          data-testid={`pick-line-${pick.team}-${pick.pickType}`}
          sx={{ mt: 0.5, height: 18, display: 'flex', justifyContent: 'center', alignItems: 'center', color: lineColor }}
        >
          <Box component="span" sx={{ position: 'relative', display: 'inline-flex', alignItems: 'center', minHeight: 12 }}>
            {icon}
            {line && (
              <Typography
                ref={lineRef}
                data-fit="line"
                component="span"
                variant="caption"
                fontWeight={600}
                style={{ fontSize: `${fontSize}px` }}
                sx={{ letterSpacing: '-0.02em', whiteSpace: 'nowrap', lineHeight: 1 }}
              >
                {line}
              </Typography>
            )}
          </Box>
        </Box>
      )}
    </Box>
  );
}
