# Changelog

Notable changes to IV League, most recent first. For admins — see the version footer for the exact build SHA if you need to correlate with a specific deploy.

Format: `## ` release headings and single-line `- ` bullets only — no bold, links, or multi-line/nested bullets. The admin Changelog page renders this with a small hand-rolled parser (`parseChangelog.ts`), not a full Markdown engine; anything outside this subset renders as literal syntax instead of being formatted. A test guards this file against drifting outside the subset.

## 2026-12-22
- NFL playoffs: picking both the spread and the Over/Under on the same game's home team now saves both; the second pick used to look saved but was dropped.
- Spreads: when ESPN has no odds for a game as the week's spreads post, it is checked again every hour until the odds arrive or it kicks off, for NFL and CFB, so it can still be picked (Job Manager: NFL Missing Odds and CFB Missing Odds). Nothing runs hourly when no game is missing odds.
- Spreads: a pick'em game (listed by ESPN as PK instead of a number) now gets its line of 0 and can be picked; it used to be left out.
- Database: daily background jobs now all run around 6am CST, so they wake the database once instead of four times.
- NFL Scores: other members' picks now appear at each game's scheduled kickoff, the moment picks lock, the same as CFB; they no longer show early when ESPN is down, or disappear from past weeks.

## 2026-12-20
- Your Picks: tap a pick to open the Scores page on that game.
- Home page: a new phone or reinstalled app now shows "Notifications aren't on for this device" with a Turn on button when your alerts still go to another device.
- Your Picks: each pick's bubble now shows its line under the team name (e.g. DET +16.5, or ▲ 48.5 / ▼ 51 for Over/Under), with the win, loss or lock icon beside the team name.

## 2026-12-11
- Admins: a daily Schedule Check job compares the NFL and CFB schedules with ESPN and posts to the job-failure Discord channel if a postseason game would fall outside its round.
- CFB: the CFP National Championship (Mon 1/25, 7:30 PM ET) is now inside its own round, so its spread loads, it scores live and its final saves; CI now checks every ESPN postseason game lands in exactly one round, and the current round no longer switches before its last game is played.

## 2026-12-03
- Scores and spreads: ESPN started refusing our server on Dec 2, which stopped live scores and Week 13's spread load; NFL and CFB scoreboards now read from ESPN's site.web.api host, which still answers.
- Alerts: when ESPN blocks our server (HTTP 403), the spread-job and live-score outage alerts now say "ESPN refused our requests (HTTP 403)" instead of a generic failed-request message, for NFL and CFB.

## 2026-11-13
- CFB rankings: a team that drops out of the AP Top 25 no longer keeps its old rank on its upcoming games (Northwestern was still showing #20 next to Ohio State, the real #20).

## 2026-11-11
- Winners now see a short, silent celebration on the dashboard the first time they open it after winning a week that is fully final: a trophy, their covered picks with the margins, and the winnings counting up. A tap anywhere dismisses it, and it plays once per win.

## 2026-11-09
- Scores matrix re-sorts live: players whose live pick isn't covering right now move to the top, so you can see who's about to be knocked out.

## 2026-11-02
- Scores matrix key is organized for phones: a Picks group and a Players group, each in two aligned columns with shorter labels.
- Scores matrix lists members with games still to play first (the people you're rooting against), then members who already won the week (now marked with a check), then members who are out.
- Scores page game cards now show how far each side is past its spread while a game is live (green +10 covering, red −3.5 short), and in the postseason the total against the Over and Under lines.

## 2026-11-01
- Scores matrix: live picks now carry a red LIVE tag instead of a small corner dot, which on a green covering pick could read as losing.
- Scores matrix now shows who's still alive: live games show whether each pick is covering right now (striped, with the margin) instead of looking already final, members who are out are faded with a skull and listed last, and picks hidden until kickoff show a lock.

## 2026-10-26
- Team logos load faster and no longer get stuck as a grey team-name badge after a weak-signal moment: a failed logo retries, and logos are now cached on your phone and a third of their old download size

## 2026-10-25
- Mostly sunny and mostly clear (night) games now show the same sun-and-cloud or moon-and-cloud weather icon style as every other game, instead of two mismatched icons (a sun behind a small cloud by day, a shrunken moon behind a cloud at night)

## 2026-10-22
- Fixed the "A new version is available" banner that never went away after tapping Refresh (installed app on Android): it now compares against the website's own deployed build, not the separately deployed backend.
- New opt-in push in Notifications settings: "Notify me when spreads are up" sends one push naming the sport and week as soon as that week's spreads post, to members of a league in that sport (NFL and CFB each have their own setting).

- Spread release card leads with when spreads drop (e.g. Thu 9:15 AM) and how long until then, with a live mm:ss countdown in the last hour — no more frozen seconds digit

## 2026-10-19

- The server now runs on .NET 10 (the current long-term-support release) instead of .NET 9, with EF Core 10 and the matching Postgres driver; no behavior change
- The app now moves to the next week (NFL and college) 1 day before its spread lock instead of 2, so a week stays current until its last game — Thanksgiving week's early Wednesday lock had cut off the previous week's Monday-night game
- A league created mid-season now defaults its Start Week to the first week that isn't over yet (NFL and college), never to one that has already been played
- Results, standings and money now update within a minute or two of each game going final (NFL and college), instead of waiting for the next scheduled scores check — a 3:25 kickoff no longer waits until 7:40pm, or a Sunday night game until 1am
- Admin Job Manager lists each category's jobs soonest-first, so the next NFL spread job shows as the upcoming week instead of week 10, and shows one NFL Scores and one CFB Scores row (next run across all their times) instead of one row per time
- Admin Job Manager League column now shows NFL or CFB for scores, spreads, rankings and juice jobs (juice by its league's sport) instead of being blank

## 2026-10-15

- CFB now runs off one season schedule table, the same shape as NFL's: each week says whether it counts for IV League, its round type (CFP weeks use ESPN's playoff feed) and its scoring format, and AP rankings are stored by our week number

## 2026-10-14

- The week selector's weeks, postseason split and every week or round name now come from the season schedule table, and notifications use the same names (e.g. Wild Card Weekend, CFP Semifinals)
- CFB weeks are numbered by slate (1-18) throughout, and past CFB seasons can now be browsed week by week
- ESPN's own week numbering is no longer used anywhere; weeks are always matched by the schedule's dates
- Each week's required pick count and postseason flag now come from the season schedule table instead of code, so pick limits, teases, the leaderboard and the Rules page all read the same values (no change to the counts themselves)
- The Rules page's playoff rounds now use the schedule's round names, e.g. Wild Card Weekend and Super Bowl LXI

## 2026-10-11

- Fixed the loading spinner on app launch jumping from the middle of the screen to the top — it now stays centred, in the same colour, from splash screen to app

## 2026-10-09

- Fixed the home-screen app going to a blank white screen when opened on a weak signal — it now opens from a saved copy, shows a loading screen with a Retry button, and no longer waits on Google Fonts
- When the app can't reach the server it now offers Retry (and retries by itself once the signal returns) instead of sending signed-in users to the login page
- Game weather icons are now picked from ESPN's forecast code, so hazy, hot, cold, windy, sleet and night conditions show a real icon instead of N/A

## 2026-10-05

- Added: tapping a live game notification opens the Scores page scrolled to that game, briefly outlined; a week-result notification opens the Leaderboard

## 2026-10-04

- Fixed: right after a score or during a timeout, live game cards showed the ball at a stale spot with a possession arrow even though nobody had the ball — the field graphic now hides until the next play
- Improved: live covering/bloody alerts now come as one notification per team that lists each of your leagues and how many picked it there (e.g. "Alpha: your pick + 1 other") instead of a separate notification per league
- Changed: the NFL and college apps now each have their own notification settings, and each app only gets its own sport's alerts — turn on push in the NFL app for NFL alerts and in the college app for college alerts (your existing settings were copied to both)
- Fixed: NFL notifications also arrived on the college app (and vice versa) when both were installed — each app now only gets its own sport's alerts
- Fixed: the first week-result notification run of the season sent a push for every already-finished week (Weeks 1-4) — a week's result can now only be pushed within 48 hours of that week ending, never later
- Improved: in dark mode, team logos switch to ESPN's dark-background versions (NFL and college), so logos with dark lettering like Ohio State's stay readable
- Fixed: Buffalo games showed Colorado's logo and colors, and some college teams (Colorado, Air Force, Jacksonville State among them) showed a text badge instead of their logo — every college team in our games now has its logo
- Improved: push notifications name teams in full ("Buffalo Bulls are covering!" instead of "BUFF") and say the sport and week the way the app does ("CFB Week 5", "NFL Wild Card") instead of "Slate 5"
- Fixed: on a phone, buttons no longer squeeze their text against (or past) their edges — Manage Account's Change Password, Change Username and Notifications buttons now stack full width, and page-header buttons like Leaderboard's Share drop below the title when there isn't room
- Improved: each Advanced section on the Notifications page now has just one Covering and one Bloody switch, instead of two unlabeled switches for each
- Improved: the Notifications settings page's Advanced sections now live directly under "Notify me about my games" and "Notify me about league activity" instead of one shared Advanced section covering both, and the Covering/Bloody toggle rows now have visible text labels instead of relying on color (green/red) alone

## 2026-10-03

- Added: if you opted in on the Notifications page's Advanced section, you now get a live push when one of your picks (or a picked opponent's game, if you opted into "others") flips between covering and not covering during the game, plus one final push once that game ends
- Fixed: the "others" live push now sends one combined notification per team ("Browns are Bloody - 3 users picked") instead of a separate near-identical push for every league member who picked that team
- Fixed: the Save preferences button on the Notifications settings page no longer stretches edge to edge on mobile — it's sized to its label like every other button in the app
- Added: plain-language explanations on the Notifications settings page for non-technical users, including what "Covering"/"Bloody" and "During game"/"At final" mean in the Advanced section

## 2026-10-02

- Added: a Notifications page under Manage Account lets you enable push notifications on this device and choose what to be notified about — nothing fires yet, this just turns on the plumbing ahead of real alerts in a follow-up release
- Added: if you opted in on the Notifications page, you now get a push the moment your week (or CFB slate) is decided either way — "You Won the Week!" once every pick covers, or "You Lost {Team} - You Lost the Week!" the instant any one pick loses

## 2026-09-27

- Fixed (security): password-reset, email-confirmation and league-invite emails now only ever link to IV League's own sites — previously a crafted request could make them link elsewhere, and for password reset that link carried a live reset code
- Improved: league pages, owner tools and the leaderboard load league details with one small query instead of pulling every member and juice row each time

## 2026-09-26

- Improved: the unconfirmed-account cleanup runs once a day (3:25am CT) instead of every hour, so the database can sleep overnight — an unconfirmed signup is now removed 24–48h after registering
- Improved: if ESPN blocks or stops answering during games, live scores keep showing the last good update instead of dropping games, polling backs off from every 15s to every 5 minutes until ESPN recovers, and admins get a Discord alert after 10 minutes of failures
- Improved: live scores update every 15s instead of 30s while a game is on, and score polling stops once every game is final (the scores job records finals) — no more re-checking finished games
- Improved: far fewer ESPN requests — score polling runs only while a game is on and otherwise sleeps until the next kickoff (no more polling every 5 minutes all week and all off-season), each day of scores is cached until it can change, and the current week/slate lookup is cached so the database can idle between uses

## 2026-09-24

- Changed: the college football national championship slate no longer applies a tease, matching the NFL Super Bowl
- Fixed: opening the Leaderboard directly (refresh or link) briefly showed "No leaderboard data yet" before the standings loaded
- Fixed: in dark mode, every page load flashed the light background for a moment before fading to dark
- Improved: leaderboards load much faster, especially for larger leagues and college football — they now read each week's results in a handful of queries instead of one per member per week
- Improved: Picks, Scores and the dashboard load noticeably faster during the season — the current week's live scores now come from the server's shared ESPN feed instead of a fresh ESPN request for every page load
- Improved: NFL Picks, Scores and past-week views load in fewer round trips — spreads and live game situations are fetched alongside the scoreboard instead of after it, and viewing a past week no longer waits up to 2.5 seconds on the current scoreboard during the off-season
- Fixed: a commissioner's tease or Start Week change could take up to an hour to show up in NFL spreads and the leaderboard; it now applies immediately
- Added: a nightly Dead Token Cleanup job (Job Manager) deletes expired and revoked sign-in tokens and revoked league invite links, which previously piled up forever

## 2026-09-23

- Improved: faster first load on phones — the app downloads about a quarter less code up front (admin, account, league-management and leaderboard screens now load on demand), drops two unused third-party scripts/fonts, and the Picks page no longer loads its whole week of data twice

## 2026-09-22

- Added: the "Your Picks" summary now shows a check or X on each pick once its game is decided (live or final), and a lock icon once a still-undecided pick's game has kicked off
- Fixed: live scores' real-time connection could go silently stale with no visible sign — the connection looked fine but wasn't receiving anything, only recovering once the slow background refresh caught up. It now notices the silence and reconnects itself within seconds
- Fixed: the "Your Picks" summary's pick chips could wrap onto a second line on a phone screen — they now always lay out in a single row on any screen size

## 2026-09-21

- Fixed: the commissioner's Members tab counted only the picks you're allowed to see, so a member's pick on a game that hadn't kicked off yet (e.g. Monday night) was left out and someone with all 4 picks in could read as "Missing (3/4)" — it now counts every pick a member has submitted, without revealing which teams

## 2026-09-19

- Fixed: on the Scores page, another league member's pick could show the same blue badge reserved for your own pick, once that game's kickoff time passed but before ESPN's status had caught up — blue now only ever means "this is my own pick"
- Fixed: a weather-delayed CFB/NFL game showed its original scheduled kickoff time instead of its live score — ESPN's "delayed" status wasn't recognized and was treated the same as "not started yet"

## 2026-09-18

- Changed: live game scores now refresh every 30 seconds while a game is in progress, instead of a flat 5 minutes all day — the same shared backend poll still serves every viewer at once, just faster during the window it actually matters
- Fixed: the Scores page's own-pick badge still wasn't showing for a game that hasn't kicked off yet, on both NFL and CFB — the badge was hidden until the game went live or final, with no exception for your own pick

## 2026-09-17

- Fixed: on desktop, the home page's Picks and Standings summaries now sit under the "Welcome Back" greeting instead of stacked on the right with the hero image and Costs, balancing the two columns so there's less scrolling to see everything
- Fixed: CFB (and, less visibly, NFL) spreads could silently fail to load for a whole week with no error shown anywhere — ESPN changed how their scoreboard data can be requested; league commissioners will now get an alert if a scheduled spread pull ever comes up empty again
- Fixed: right after making a pick, your own pick could still be missing from the Scores page's matrix view until something else happened to refresh it
- Added: the Picks page now also shows your quick "Your Picks" summary across all your leagues, same as the home page
- Fixed: Colorado's team icon was missing on CFB Picks/Scores cards — it's keyed under ESPN's real wire abbreviation now
- Fixed: a CFB pick could be scored a win even with no matching spread on record, instead of a loss, unlike NFL's equivalent logic
- Fixed: the Scores page's own-pick badge (the blue highlight showing which team you picked) could fail to show on both NFL and CFB, even though the matrix view and your own Picks page already showed it correctly
- Fixed: submitting a pick for a team with no spread posted was silently accepted instead of rejected (NFL and CFB)
- Added: CFB game cards now show a weather icon/temperature, matching NFL


## 2026-09-15

- Fixed: the authenticated "Make Picks" button and the "Pick Against the Spread" how-it-works icon on the home page showed a tennis racket instead of a football
- Added: league commissioners now see a "This Week" column on the Members tab showing which members have completed their picks for the current week/slate and which are still missing some, so you know who to chase down
- Fixed: the Scores page's matrix view was much too large on mobile — team badges, logos, and text are now sized to fit more of the grid on a phone screen instead of needing constant horizontal scrolling
- Added: a "Missing Only" filter on the Members tab's roster, so commissioners can jump straight to who still needs to pick; the table itself is also sized to fit better on a phone screen
- Fixed: usernames can no longer be set to an email address, at registration or when changing your username later
- Added: accounts that never confirm their email are now automatically removed after 24 hours, so an abandoned or mistyped registration doesn't permanently tie up someone else's real email address
- Fixed: the Members tab's "This Week" column could show "No Active Week" when checking picks actually failed, not just when there was genuinely nothing to pick — a real failure now shows a distinct "Unavailable" status with a Retry option
- Fixed: the Members tab's action buttons could shift position when toggling "Missing Only" on a phone screen
- Fixed: an expired league invite link no longer displays "Link expired" indefinitely — it's hidden a day after expiring
- Fixed: the "new version available" banner could render under the Dynamic Island on notched iPhones, making Refresh unreachable
- Added: the Members tab's pick-status column now shows the actual current week or slate (e.g. "Week 12") instead of the generic "This Week" label
- Fixed: pages could show a visible white seam below the first screenful in light mode, where the page background stopped matching its own intended flat fill color
- Fixed: the Members tab's "Missing Only"/"Show All Members" button could still shift position next to the member count chip on a phone screen when its label changed — it now always renders on its own line

## 2026-09-14

- Added: picks on the Picks page now save and unselect instantly, one tap at a time — no more Submit/Clear buttons. You can change your mind on any pick right up until its game kicks off
- Added: a "Your Picks" summary on the home page showing this week's picks for each of your leagues at a glance, with no need to open the Picks page
- Fixed: once all your picks were made for the week, Pick buttons on a game that hadn't kicked off yet (like Monday Night Football) still showed as tappable but silently did nothing — they're now disabled until you unselect an existing pick

## 2026-09-12

- Fixed: a league created after its season had already started got Tease Pts and Start Week permanently locked at whatever the creation form submitted, with no way to ever configure them — the lock now protects a league's own configured Start Week, not always the season's literal week 1, and a new league defaults Start Week to whichever week is currently underway instead of always 1
- Fixed: changing a league's Start Week on the Juice tab could silently fail to save even when the change was allowed

## 2026-09-11

- Fixed: the Scores and Picks pages could sit on stale data after switching away from the tab and back — the polling pause for a hidden tab resumed correctly, but nothing forced an immediate refresh, so it just waited out the usual 5-20 minute interval instead of updating right away
- Fixed: a stray "0" could appear next to the Scores page's "Show Only My Picks" button on a week with no picks yet
- Fixed: Forgot Password and Reset Password showed the same generic error for any failure, including being rate-limited (3 attempts/hour) — a rate-limited user now sees a clear "too many attempts, wait a few minutes" message instead
- Fixed: the Email field's floating label could look broken on Login/Forgot Password when the browser autofilled it — the browser's own autofill highlight color now matches the app's theme instead of clashing with it

## 2026-09-10

- Added: leagues can now set a Start Week (1-5, default 1) on the Juice tab so a league's season can skip early weeks — mainly for CFB leagues that want to skip week 1's often lopsided matchups. Weeks before it require no picks, don't appear on the leaderboard, and aren't billed the weekly cost; the following week settles normally, not as a doubled pot
- Added: Picks and Scores now show a clear "Week Not Scored" notice instead of an ordinary pick grid for any week before a league's configured Start Week, so members don't submit picks that silently don't count; the server also rejects a direct pick submission for those weeks
- Fixed: the Scores page's live-update connection could silently go dead for the rest of a game — a dropped network blip, laptop sleep, or wifi/mobile handoff now triggers an automatic reconnect instead of leaving live scores stuck until you reload the page
- Fixed: live scores could stay visibly stale even with a healthy connection — the server only pushed an update when the score itself changed, so a game sitting through any stretch of play with no score change (most plays) never pushed the clock, down/distance, or ball position even though they kept changing
- Fixed: an NFL Scores card could show the ball marker on the field with a blank down-and-distance caption when ESPN's live feed gave a quarter/clock but not the fuller play detail — it now shows nothing for that moment, matching how CFB already handled the same gap

## 2026-09-09

- Fixed: a live game's Scores card could show the red "red zone" border while the field position bar below it showed the ball outside any red zone — both now agree, since ESPN's red zone flag can be momentarily inconsistent with the actual yard line
- Added: real ESPN team logos as an opt-in alternative to the synthetic shield badges on Picks, Scores, and the picks matrix — off by default, no visible change yet
- Fixed: the admin Job Manager page had one generically-labeled "Run Scores Job" / "Run Spreads Job" button that only ever ran NFL's job, with no way to trigger CFB's scores or spreads jobs at all — each sport now has its own clearly-labeled button
- Fixed: a league's Tease Pts and Weekly Cost settings could be edited at any point in the season, with no protection against changing already-decided weeks' terms — Tease Pts now lock once the season starts, and Weekly Cost locks once the season's final week (Super Bowl / Championship) starts

## 2026-09-07

- Fixed: the admin League Costs page's season dropdown was a hardcoded 4-year window unrelated to any real league's history, and could bill a league its flat base cost for seasons before it ever existed — the dropdown now only offers seasons from the earliest any league has actually been configured for, and leagues that didn't exist yet in the selected season are excluded from the cost table entirely
- Fixed: the admin Changelog page's bullet text could visually overflow its card on long entries
- Fixed: the invite-link Copy/Share/Revoke button row on the league page was spaced too tightly on mobile
- Improved: sharing a league's invite link now includes the league's name and an inviting message instead of a bare url
- Fixed: CFB scores could go unsynced for a full week if a game finished Sunday afternoon or later — the fetch schedule now covers the same Sunday/Monday window NFL already does
- Fixed: a league week's payout could be settled — showing a user as losing money — before all of that week's picked games had a final score
- Fixed: a user who hadn't finished picking yet could be shown as having lost the week even before any of that week's games had started
- Fixed: an NFL game's kickoff time in our records could go stale after a flex-schedule move or weather delay, since only the spread itself was ever locked — kickoff time now keeps refreshing so late-game picking windows are tracked correctly
- Fixed: the demo environment's "current week/slate" could silently roll over into a new real NFL/CFB season with no demo data once the real calendar crossed that season's start, breaking Picks/Scores/Leaderboard in demo mode — demo now resolves "current" against a clock pinned to its own seeded data instead of the real wall clock

## 2026-09-08

- Fixed: a CFB game that kicked off Monday night had no scheduled fetch after it finished — scores now also refresh early Tuesday morning, matching the existing post-Monday-Night-Football fetch NFL already has
- Improved: the leaderboard now settles already-decided users right away instead of showing everyone as $0 while a single pick is still pending — the still-in-progress week's column is labeled "Not Final" until every pick that week has a result
- Added: the installed home-screen icon for each sport now shows a small NFL or CFB badge, so the two apps are distinguishable by icon alone instead of only by the label underneath
- Fixed: sharing a league invite link on a browser without native share support (e.g. most desktop browsers) silently copied just the bare url to the clipboard, dropping the inviting message entirely
- Added: shared links now have a real title, description, and image for link previews in apps that build their own instead of using the share sheet's message
- Fixed: the Picks and Scores pages let you navigate past the current week into weeks that hadn't opened yet, including showing clickable pick buttons for a week with no released spread — navigation is now capped at the real current week, and picks for any other week are rejected server-side
- Fixed: clicking "My Picks" or "Scores" while already on that page didn't return you to the current week if you'd navigated away — it now always does
- Fixed: on CFB, the Picks page still let you navigate past the current week all the way to the end of the season — the fix above only covered NFL; Picks now caps at the current week on both sports the same way Scores already did
- Fixed: a CFB score missed by the scheduled fetch (e.g. a Monday-night game) could never be recovered even by re-running the scores job, once that week's window had closed — the job now always checks ESPN fresh instead of only replaying whatever was already saved
- Fixed: NFL scores and spreads relied on ESPN's own week numbering to sort games into the right week, which could misfile a rescheduled or late-finishing game — both now go by our own schedule dates instead, matching how CFB already worked

## 2026-09-06

- Added: live field position now highlights only the actual 20-yard red zone (near whichever goal the ball is closest to) instead of tinting the entire field, and the game card gets a red outline while a live game is in the red zone, so it's spottable at a glance across a list of games
- Removed: the dead "Manage Account" button on the Manage Account page — it just navigated to the page you were already on and did nothing
- Fixed: the live field position ball marker was still on the wrong side whenever the away team had the ball (a follow-up correction to the same-day fix below) — the field-position yard line is a fixed coordinate measured from the home team's own goal regardless of possession, not from whichever team currently has the ball
- Fixed: live field position ball marker rendered on the wrong side of the field whenever the home team had possession, since the home team's own goal is on the right of the on-screen bar but the marker position was never mirrored for it

## 2026-09-05

- Added: users can now change their own username from the Account page, without needing to contact an admin
- Fixed: email subject lines with special characters (e.g. an em-dash) could render as garbled text in the received email
- Fixed: on the Scores page, an away team that "backdoor covered" its own teased spread (e.g. lost the game outright but by less than its spread) could show a red loss icon instead of green — the away result was being derived by inverting the home team's result, which only works when spreads are mirror images, but this league's tease makes them asymmetric
- Fixed: postseason Over/Under picks had the same issue as the spread backdoor-cover bug above — the Under result was derived by inverting the Over result, and CFB additionally showed the raw untaxed total instead of the teased one; the Picks page also showed the same single number for both the Over and Under buttons instead of each side's real line

## 2026-09-04

- Fixed: the page background retiled every screen-height down any page taller than one viewport (Rules, Changelog, and others), creating a visible seam every scroll — root cause of the repeated "background looks inconsistent" reports; fixed once at the CSS source instead of per-page
- Fixed: returning to the installed iOS home-screen app from the Safari sheet opened by "Switch to CFB/NFL" could leave the top bar rendered under the Dynamic Island/status bar until the next reload
- Fixed: a CFB or NFL game with an unusual ESPN status (postponed, delayed, canceled, rain delay, forfeit) could get stuck showing an incorrect status like Final for every other game that week too, since one unrecognized status previously broke parsing for the entire week's scoreboard
- Fixed: a CFB or NFL game could silently show as Final before it even started if ESPN's response was ever missing the status field outright — that field now fails loudly and falls back to Scheduled instead of defaulting to Final
- Fixed: a CFB team with two games landing in ESPN's same weekly scoreboard fetch (e.g. an early-season opener plus that week's real game) could briefly show the wrong game's score and status, since the live fetch queried ESPN by its own week number instead of our own scheduled date range
- Fixed: the admin Job Manager's "run now" button for CFB scores was broken and always failed; the NFL scores button had a related bug where it could trigger the wrong sport's job
- Fixed: "Switch to CFB/NFL" from an installed home-screen app always dropped into the browser with no way back into the app — this control is now hidden inside an installed app (it's still on the regular website); each sport's installed home-screen icon is now labeled distinctly instead of both reading "IV League"

## 2026-09-03

- Fixed: CFB Picks and Scores pages showed the raw Vegas spread with no league juice (tease) applied, unlike NFL — both sports now share the same spread-plus-juice calculator
- Added: CFB Picks and Scores pages now show a team's AP Top 25 rank (e.g. #3) next to its name when ranked
- Added: team badges for 17 CFB opponents that previously fell back to a plain-text badge (ACU, Ball State, ECU, Furman, Idaho, Louisville, Marshall, Missouri State, Oregon State, Tennessee, Tennessee State, Texas A&M's alternate abbreviation, Texas State, UAPB, North Texas, UTEP, Utah Tech)
- Changed: Picks and Scores pages now list games by kickoff time, then by AP rank as a tiebreaker (CFB only — NFL games have no rank, so this stays a pure time sort there)
- Added: this Changelog page (admin-only)
- Fixed: an installed iOS/Android home-screen app could stay on a stale build indefinitely — it now re-checks for updates immediately when reopened, instead of only on a 5-minute timer that pauses while backgrounded
- Changed: NFL league platform cost is now $200 base / $20 per head (CFB unchanged at $100 / $10)
- Removed: the Share button on the Scores page — it only ever linked to the site itself, nothing worth sharing
- Added: a daily catch-up job for CFB rankings capture, so a missed Monday run or a Tuesday CFP release doesn't leave a week's eligibility data stale
- Fixed: the CFB leaderboard showed every remaining week of an in-progress season as a missed pick instead of stopping at the current week, matching NFL's behavior
- Fixed: the season selector on Picks, Scores, and Leaderboard offered years before a league had even started (e.g. a brand-new league showing 2020) — it's now bounded by that league's own earliest configured season
- Fixed: CFB AP Top 25 rankings could be stored more than once per team per week — now one row per team per week, as intended
- Changed: tapping "Switch to CFB/NFL" from an installed home-screen app now shows it will open in the regular browser, since each sport is a separate installed app on iOS
- Fixed: in dark mode, cards could blend almost invisibly into the page background near the bottom of a long page (most visible on the Changelog page) because the page background's own color matched card backgrounds exactly — they're now always visibly distinct

## 2026-09-02

- Fixed: an already-registered user invited to a league (NFL or CFB) wasn't getting an accept/decline notification — both the admin invite page and the shareable invite-link flow were missing the existing-user check
- Fixed: Job Manager's "Last Succeeded"/"Last Failed" columns were blank for most jobs — only 2 of 12 job types were ever reporting their status
- Fixed: dark-mode background looked inconsistent while scrolling on My Leagues, Rules, Invitations, User Management, and Job Manager
- Fixed: the Invite Player / Generate Invite Link / Add User buttons had no visible gap between them on narrow screens
- Removed: Job Manager's "Show background jobs" toggle — it hid dynamic jobs (including Juice Reminder/Lock) by default
