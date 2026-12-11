# Handoff: Men's March Madness control table (`CbbSeasonWeekConfigs`)

Brief for a Claude Code agent working in `frizat82/fourplay_web`. Read `CLAUDE.md` first and follow it: TDD, run `/pick-rules` before any pick logic, feature branch → `dev` → `main`, regular merges only.

## Goal

A control table for men's college basketball (CBB), so March Madness 2027 can run as a third sport alongside NFL and CFB. CBB doesn't exist in the app yet. This brief covers only the control table and its seed rows. The rest of the sport (ESPN client, cache, adapter, picks, spreads job, leagues) is separate work, and it has to reuse the shared NFL/CFB implementations, not copy them (see CLAUDE.md, "NFL/CFB Code Sharing").

## Decision: model it on the NFL table, not the CFB one

`CfbSeasonWeekConfig` uses `DateOnly` windows (`WeekStartDate`/`WeekEndDate`). `CfbCurrentSlateService` reads them as UTC midnight to 23:59:59 (`StartUtc`/`EndUtc`). UTC midnight is 8 PM Eastern. The tournament's rounds run back to back, so every evening game on a round's last day would land in the next row:

| Game (ET) | UTC | Would land in |
|---|---|---|
| Fri 3/19 night Round of 64 games | Sat 3/20 | Round of 32 |
| Sun 3/21 night Round of 32 games | Mon 3/22 | gap |
| Fri 3/26 night Sweet 16 games | Sat 3/27 | Elite 8 |
| Sat 4/3 second Final Four game, 8:50 PM | 00:50 Sun 4/4 | gap |
| Mon 4/5 Championship, 8:50 PM | 00:50 Tue 4/6 | no row |

While those games were live, the app would resolve the wrong round:
- Live covering/bloody pushes (`LivePickTransitionService` → current period) would find no picks and send nothing.
- The picks and scores pages would switch rounds mid-game.
- The title game would belong to no round.

Padding the dates can't fix this: the UTC day 3/20 holds both Friday-night Round of 64 games and Saturday Round of 32 games.

**So:** use timestamp windows like `NflSeasonWeekConfig` (`WeekStartDatetime`/`WeekEndDatetime`, resolved through `SeasonWindowResolver`), with round boundaries at **06:00 UTC (2 AM EDT)**. Every late game is over by then, and every lock comes after it.

Keep `IControlTableWeek`, `WeekRuleChecks` (enums stored as text) and the same check constraints:
- ScoringFormat ↔ RequiredPicks: Standard=4, Divisional=3, Conference=2, Final=1, None=0.
- `IsPostSeason` = WeekType in (ConferenceChampionships, Playoff).
- Scope ↔ round number.
- WeekLabel is non-empty.

## Seed rows

Load them in the EF migration with `InsertData`, as CFB did in `20260629155624_CfbSeasonWeekConfigTable.cs`. Don't use a hand-run SQL script.

All times are UTC. Windows are contiguous: each ends one second before the next starts.

| # | Label | WeekType | ScoringFormat | Picks | In scope | Start | End | SpreadLock |
|---|---|---|---|---|---|---|---|---|
| – | First Four (not bet) | Dead | None | 0 | no | 2027-03-16 06:00 | 2027-03-18 05:59:59 | 2027-03-16 06:00 |
| 1 | Round of 64 | Playoff | Standard | 4 | yes | 2027-03-18 06:00 | 2027-03-20 05:59:59 | 2027-03-18 06:15 |
| 2 | Round of 32 | Playoff | Standard | 4 | yes | 2027-03-20 06:00 | 2027-03-22 05:59:59 | 2027-03-20 06:10 |
| – | gap | Dead | None | 0 | no | 2027-03-22 06:00 | 2027-03-25 05:59:59 | 2027-03-22 06:00 |
| 3 | Sweet 16 | Playoff | Standard | 4 | yes | 2027-03-25 06:00 | 2027-03-27 05:59:59 | 2027-03-25 13:10 |
| 4 | Elite 8 | Playoff | Conference | 2 | yes | 2027-03-27 06:00 | 2027-03-29 05:59:59 | 2027-03-27 12:10 |
| – | gap | Dead | None | 0 | no | 2027-03-29 06:00 | 2027-04-03 05:59:59 | 2027-03-29 06:00 |
| 5 | Final Four | Playoff | Conference | 2 | yes | 2027-04-03 06:00 | 2027-04-04 05:59:59 | 2027-04-03 12:10 |
| – | gap | Dead | None | 0 | no | 2027-04-04 06:00 | 2027-04-05 05:59:59 | 2027-04-04 06:00 |
| 6 | Championship | Playoff | Final | 1 | yes | 2027-04-05 06:00 | 2027-04-07 05:59:59 | 2027-04-05 14:50 |

The lock times are estimates: first tip minus 10 hours (DST starts 3/14/2027). Update them after Selection Sunday (3/14/2027). Every lock must fall inside its own row's window. The Round of 64 lock is only 15 minutes after its start.

## Open decisions for the owner

1. **Season value.** Recommend **2026**, the house start-year convention: the Feb 2027 Super Bowl is NFL Season 2026, and CFB uses its start year. ESPN's men's basketball API calls this season 2027, so the ESPN client maps between the two. Whatever value is chosen, every CBB league needs a `LeagueJuiceMapping` row for that same season. `JuiceTiers.For` reads the tease from it, and live scoring skips a league that has no mapping.
2. **Sweet 16 at Standard/4** gets the full regular tease (`Juice`). Divisional/3 would use `JuiceDivisional`.
3. **The Championship is not "straight up."** Final/1 gets a tease of 0: the real spread, the same as the Super Bowl. Winner-only picking would be new code.
4. **Final Four at Conference/2** means picking both games.

## Tests to write first (red)

- Window resolution:
  - Fri 2027-03-19 22:00 ET resolves to the Round of 64.
  - Sat 2027-03-20 12:00 ET resolves to the Round of 32.
  - Mon 2027-04-05 23:30 ET resolves to the Championship.
  - Sun 2027-04-04 00:30 ET resolves to the Final Four.
- Every in-scope row's `SpreadLockDatetime` falls inside its own window.
- The windows are contiguous, with no gaps or overlaps across the season.
- The check constraints reject a bad row (for example Standard with 3 picks, or Playoff with `IsPostSeason`=false). These need Testcontainers Postgres, not SQLite (CLAUDE.md).
