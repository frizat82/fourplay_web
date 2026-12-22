using FourPlayWebApp.Server.Data;
using FourPlayWebApp.Server.Jobs;
using FourPlayWebApp.Server.Models.Identity;
using FourPlayWebApp.Server.Services;
using FourPlayWebApp.Server.Services.Interfaces;
using FourPlayWebApp.Server.Services.Repositories;
using FourPlayWebApp.Server.Services.Repositories.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.RateLimiting;
using Quartz;
using Serilog;
using Serilog.Formatting.Compact;
using System.Text;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Serilog
builder.Host.UseSerilog((context, services, configuration) => configuration
    .WriteTo.Console(new CompactJsonFormatter()).Enrich.FromLogContext()
    .MinimumLevel.Override("Quartz", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("System.Net.Http.HttpClient", Serilog.Events.LogEventLevel.Warning)
    .ReadFrom.Services(services));

// Add services to the container.
var rawConnectionString = builder.Configuration.GetConnectionString("POSTGRES_CONNECTION_STRING") ??
                          throw new InvalidOperationException("Connection string 'POSTGRES_CONNECTION_STRING' not found.");

// Support both postgres:// URL format and Npgsql key=value format
var connectionString = FourPlayWebApp.Server.Infrastructure.PostgresConnectionString.Normalize(rawConnectionString);
builder.Services.AddOptions();
builder.Services.AddControllersWithViews();
#region Email
// Validate critical configuration early (fail fast)
var emailUser = Environment.GetEnvironmentVariable("FOURPLAY_EMAIL_USER");
var emailPass = Environment.GetEnvironmentVariable("FOURPLAY_EMAIL_PASS");
if (string.IsNullOrWhiteSpace(emailUser) || string.IsNullOrWhiteSpace(emailPass))
{
    Log.Error("Missing required email configuration: FOURPLAY_EMAIL_USER and FOURPLAY_EMAIL_PASS must be set. Aborting startup.");
    throw new InvalidOperationException("Missing required email configuration: FOURPLAY_EMAIL_USER and FOURPLAY_EMAIL_PASS must be set.");
}
// Add Email Sender
builder.Services.AddTransient<IEmailSender, GoogleEmailSender>();
builder.Services.AddTransient<IEmailSender<ApplicationUser>, GoogleEmailSender>();
#endregion
#region Odds and Scores
// site.api.espn.com is an undocumented, unofficial endpoint (ESPN's own frontend API, not a
// supported developer product) that started rejecting our honest identity with 403s (verified
// 2026-08-05 — see PR discussion). The default HttpClient sends no User-Agent at all, and
// neither an empty one nor a normal branded one ("IVLeagueApp/1.0...") gets through; only the
// unmodified default signature of a handful of common HTTP libraries does. This is a stopgap,
// not a stable integration — it can stop working without notice at any time, since it's
// leaning on an access-control gap rather than a sanctioned API contract. Tracked as a real
// follow-up: move off this endpoint onto a licensed sports-data provider.
//
// 2026-12-02 ~17:59 UTC: site.api.espn.com started answering every request from our Railway server
// with 403 (Akamai), with no deploy on our side; the curl User-Agent no longer helps. From other
// networks the identical request (and any User-Agent, even none) still got 200, so the block is on
// Railway's egress, not on the request (verified 2026-12-03 from two non-Railway networks; not
// verifiable from inside Railway). Other projects report the same Akamai blocking of cloud IPs in
// 2026, with the twin host site.web.api.espn.com still answering. It serves byte-identical
// /apis/site/v2 JSON, so both sports' scoreboards now read from it (over https). Odds stay on
// sports.core.api.espn.com. All three clients share one configuration: EspnHttpClients.
// One cache of ESPN day responses for both sports' API services (see EspnDayCache).
builder.Services.AddSingleton<EspnDayCache>();
builder.Services.AddHttpClient<IEspnCoreOddsService, EspnCoreOddsService>(EspnHttpClients.ConfigureOdds);
builder.Services.AddHttpClient<IEspnApiService, EspnApiService>(EspnHttpClients.ConfigureScoreboard);
builder.Services.AddHttpClient<ICfbApiService, CfbApiService>(EspnHttpClients.ConfigureScoreboard);
var isDemoMode = builder.Configuration["DEMO_MODE"] == "true";
var isDemoReplayMode = builder.Configuration["DEMO_REPLAY_MODE"] == "true";
var seedsDemoData = isDemoMode || isDemoReplayMode;

if (isDemoReplayMode)
{
    // frizat-703.6: one ReplayCacheService instance backs BOTH sports' live-data endpoints and
    // SSE streams, advancing on an explicit test-only trigger instead of a timer — see
    // ReplayCacheService's own doc comment.
    builder.Services.AddSingleton(sp => ReplayCacheService.LoadFromFixtureFiles(
        Path.Combine(sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath, ".."),
        sp.GetRequiredService<INflCurrentWeekService>()));
    builder.Services.AddSingleton<IEspnCacheService>(sp => sp.GetRequiredService<ReplayCacheService>());
    builder.Services.AddSingleton<ICfbCacheService>(sp => sp.GetRequiredService<ReplayCacheService>());
}
else if (isDemoMode)
{
    builder.Services.AddSingleton<IEspnCacheService, DemoEspnCacheService>();
    builder.Services.AddSingleton<ICfbCacheService, DemoCfbCacheService>();
}
else {
    builder.Services.AddSingleton<IEspnCacheService, EspnCacheService>();
    builder.Services.AddSingleton<ICfbCacheService, CfbCacheService>();
}

if (seedsDemoData)
    builder.Services.AddScoped<DemoDataSeeder>();
// Add HttpClient for Gridiron Uniforms and register Jersey cache service
builder.Services.AddHttpClient<IJerseyCacheService, JerseyCacheService>(c => {
    c.BaseAddress = new Uri("https://www.gridiron-uniforms.com/GUD/");
    // Some servers dislike aggressive headers; set a reasonable user agent
    c.DefaultRequestHeaders.UserAgent.ParseAdd("IVLeagueJerseyCache/1.0");
    c.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("text/html"));
});
#endregion
// Evicts the schedule-table cache after any save that touches those tables (see ScheduleCache).
builder.Services.AddSingleton<ScheduleCacheInterceptor>();
builder.Services.AddDbContextFactory<ApplicationDbContext>((sp, options) => {
    options.UseNpgsql(connectionString);
    options.AddInterceptors(sp.GetRequiredService<ScheduleCacheInterceptor>());
    if (builder.Environment.IsDevelopment()) {
        options.EnableSensitiveDataLogging();
        options.EnableDetailedErrors();
    }
    // Suppress the EF Core 9 startup check that blocks migration application.
    // Pending migrations are applied immediately below via db.Database.Migrate().
    options.ConfigureWarnings(w =>
        w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
});
builder.Services.AddDatabaseDeveloperPageExceptionFilter();


builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedEmail = true;   // block until confirmed
        options.SignIn.RequireConfirmedAccount = true; // ASP.NET 6+ templates use this
        // --- Lockout settings ---
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15); // lockout duration
        options.Lockout.MaxFailedAccessAttempts = 5; // number of allowed failed attempts
        options.Lockout.AllowedForNewUsers = true; // apply lockout to new users
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();
// JWT (validated server-side). We'll read the token from a HttpOnly cookie.
var jwtSection = builder.Configuration.GetSection("Jwt");
if (string.IsNullOrWhiteSpace(jwtSection["Key"]))
{
    Log.Error("Missing required JWT configuration: Jwt:Key must be set. Aborting startup.");
    throw new InvalidOperationException("Missing required JWT configuration: Jwt:Key must be set.");
}
var keyBytes = Encoding.UTF8.GetBytes(jwtSection["Key"]!);

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme    = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwtSection["Issuer"],
            ValidAudience = jwtSection["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        // Read JWT from HttpOnly cookie "AuthToken"
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Cookies.TryGetValue("AuthToken", out var token))
                {
                    context.Token = token;
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", p => p.RequireRole("Administrator"));

// Register Refresh Token Service
builder.Services.AddScoped<IRefreshTokenService, RefreshTokenService>();

// Register JwtTokenService
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();

// Rate limiting configuration for auth endpoints
builder.Services.AddRateLimiter(options =>
{
    // Return 429 when limits are exceeded
    options.RejectionStatusCode = 429;

    // Login endpoint: 5 requests per minute per IP in real environments. In DEMO_MODE (CI/demo
    // stack only — never real production, see the isDemoMode flag above) this was the root cause
    // of flaky "Demo replay e2e tests" runs: the replay specs legitimately log in as multiple
    // distinct users (admin via API context, admin/Alice via the browser) from the SAME CI runner
    // IP, and Playwright's CI retry policy (2 retries) re-issues both logins on any transient
    // failure — quickly exceeding 5/min, then cascading, since every retry after that fails
    // immediately at the login step once already throttled. Raised generously here since this
    // limiter's purpose (block credential-stuffing against real users) doesn't apply to a
    // demo/CI backend's own trusted runner traffic.
    options.AddFixedWindowLimiter("auth", opt =>
    {
        opt.PermitLimit = isDemoMode ? 100 : 5;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    // Refresh endpoint: reasonably permissive but limited
    options.AddFixedWindowLimiter("refresh", opt =>
    {
        opt.PermitLimit = 30;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    // Registration endpoint: 3 attempts per 5 minutes per IP
    options.AddFixedWindowLimiter("register", opt =>
    {
        opt.PermitLimit = 3;
        opt.Window = TimeSpan.FromMinutes(5);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    // Forgot password endpoint: 3 attempts per hour per IP
    options.AddFixedWindowLimiter("forgot", opt =>
    {
        opt.PermitLimit = 3;
        opt.Window = TimeSpan.FromHours(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });

    // Public, unauthenticated, no-side-effect endpoints (e.g. /api/version): generous but bounded,
    // so an unthrottled scanner/bot can't hit them at unlimited volume the way every other
    // anonymous endpoint in this app is already protected from.
    options.AddFixedWindowLimiter("public", opt =>
    {
        opt.PermitLimit = 60;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        opt.QueueLimit = 0;
    });
});


builder.Services.AddAuthorization();
builder.Services.AddMemoryCache();

// CORS — allow configured origins (comma-separated ALLOWED_ORIGINS env var).
// Fails fast in non-Development when ALLOWED_ORIGINS is unset to prevent wildcard CORS in prod.
var allowedOrigins = FourPlayWebApp.Server.Infrastructure.StartupValidation.ParseAndValidateCorsOrigins(
    Environment.GetEnvironmentVariable("ALLOWED_ORIGINS"),
    builder.Environment.IsDevelopment());
// Email links (reset, confirm, invite) are checked against this same parsed list — see EmailLinkOrigins.
builder.Services.AddSingleton(new FourPlayWebApp.Server.Infrastructure.EmailLinkOrigins(allowedOrigins));
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        if (allowedOrigins.Length > 0)
            policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
        else
            policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod(); // Dev only — validated above
    });
});
// Add Invitation Service
builder.Services.AddScoped<IInvitationService, InvitationService>();
builder.Services.AddScoped<ILeagueInviteLinkService, LeagueInviteLinkService>();
builder.Services.AddScoped<ILeagueMembershipInviteService, LeagueMembershipInviteService>();

// Push notifications (frizat-tgk Phase 1): preferences/subscription CRUD + VAPID-signed Web Push
builder.Services.AddScoped<INotificationPreferencesService, NotificationPreferencesService>();
builder.Services.AddScoped<IPushSubscriptionService, PushSubscriptionService>();
// Read once at startup — WebPushSender and NotificationsController must agree on whether VAPID is
// configured, so both read this single instance instead of independently re-reading env vars.
builder.Services.AddSingleton(VapidOptions.FromEnvironment());
builder.Services.AddHttpClient<IPushSender, WebPushSender>();
// Phase 2: shared dispatch call site (preferences check + non-prod suppression) for every real
// trigger — WeekResultNotificationService now, the live-pick watcher later.
builder.Services.AddScoped<INotificationDispatcher, NotificationDispatcher>();
builder.Services.AddScoped<IWeekResultNotificationService, WeekResultNotificationService>();
builder.Services.AddScoped<ISpreadsPostedNotificationService, SpreadsPostedNotificationService>();

// Phase 3: live per-pick transitions. LiveScoreSnapshotStore is the one piece of state that must
// survive across the per-recompute DI scope LivePickNotificationWatcher creates; everything else
// (including ILivePickTransitionService itself) is ordinary Scoped so tests can inject plain mocks.
builder.Services.AddSingleton<LiveScoreSnapshotStore>();
// frizat-fcx.2: each sport's live cache, and each sport's picks/period/spreads, in one registry each.
builder.Services.AddSingleton<LiveScoresSources>();
builder.Services.AddScoped<NflLivePicks>();
builder.Services.AddScoped<CfbLivePicks>();
builder.Services.AddScoped<SportLivePicks>();
builder.Services.AddScoped<IPickLiveNotificationStateService, PickLiveNotificationStateService>();
builder.Services.AddScoped<ITeamLiveNotificationStateService, TeamLiveNotificationStateService>();
builder.Services.AddScoped<ILivePickTransitionService, LivePickTransitionService>();
builder.Services.AddHostedService<LivePickNotificationWatcher>();
// Saves final scores the moment a game ends (both sports) — see FinalScoresWatcher. Registered
// unconditionally; it checks the scores jobs exist, which demo stacks never register.
builder.Services.AddHostedService<FinalScoresWatcher>();

builder.Services.AddScoped<ISpreadCalculatorProvider, SpreadCalculatorProvider>();
builder.Services.AddSingleton<ILeaderboardService, LeaderboardService>();
builder.Services.AddScoped<ICfbLeaderboardService, CfbLeaderboardService>();
builder.Services.AddSingleton<ILeagueRepository, LeagueRepository>();
builder.Services.AddScoped<ICfbRepository, CfbRepository>();
builder.Services.AddScoped<ICfbPicksRepository, CfbPicksRepository>();
builder.Services.AddSingleton<INflCurrentWeekService, NflCurrentWeekService>();
// Injectable clock for NflSpreadJob/CfbSpreadJob's lock-time write guard (SpreadLockGuard) — lets
// tests control "now" exactly instead of depending on the real wall clock. Always the real clock:
// every consumer of this shared singleton other than NflCurrentWeekService/CfbCurrentSlateService
// below (LeaderboardService, CfbLeaderboardService, LeagueJuiceScheduleSource,
// CfbRankingCaptureJob, DiscordJobFailureNotifier) has never been vetted against a frozen demo
// clock, so freezing it here would silently reach all of them too.
builder.Services.AddSingleton(TimeProvider.System);
// frizat-tf2: NflCurrentWeekService/CfbCurrentSlateService's "what's current" resolution gets its
// own, separately-keyed clock instead of sharing the singleton above, so the frozen clock stays
// scoped to exactly the two services it's for. Frozen at DemoDataSeeder.DemoFrozenNow in BOTH
// DEMO_MODE and DEMO_REPLAY_MODE (seedsDemoData covers both), so "current week/slate" always
// resolves against whatever season the seeder actually populated — otherwise the real wall clock
// crossing a real NFL/CFB season rollover mid-CI-run silently strands the demo/replay dataset on a
// season with no data. Replay mode is NOT exempt from this: its own NflSeasonWeekConfigs row
// (SeedReplayGameSpreadAsync) used to self-heal relative to the real clock specifically so it would
// always resolve as current, but SeasonWindowResolver's early-activation rule can still jump ahead
// to a real, unseeded future season's window the moment real wall-clock comes within 1 day of
// it — regardless of how recently the replay row's own lock passed (the same bug this fix already
// closed for regular demo mode, one call site later). SeedReplayGameSpreadAsync now anchors that
// row to this same frozen clock instead, so both sides of the "what's current" check agree
// unconditionally.
builder.Services.AddKeyedSingleton<TimeProvider>(CurrentWeekClock.Key, seedsDemoData
    ? new FrozenTimeProvider(DemoDataSeeder.DemoFrozenNow)
    : TimeProvider.System);
builder.Services.AddScoped<ICfbCurrentSlateService, CfbCurrentSlateService>();
builder.Services.AddSingleton<ICfbLiveScoreFetcher, CfbLiveScoreFetcher>();
builder.Services.AddSingleton<INflLiveScoreFetcher, NflLiveScoreFetcher>();
builder.Services.AddScoped<NflSpreadScheduleSource>();
builder.Services.AddScoped<CfbSpreadScheduleSource>();
builder.Services.AddScoped<LeagueJuiceScheduleSource>();
builder.Services.AddScoped<ScheduleCoverageCheck>();
// Register job observer for observability
builder.Services.AddSingleton<IJobObserverService, JobObserverService>();

#region Quartz
// Quartz
builder.Services.AddScoped<IJob, NflScoresJob>();
builder.Services.AddScoped<IJob, NflSpreadJob>();
builder.Services.AddScoped<IJob, NflSpreadSchedulerJob>();
builder.Services.AddScoped<IJob, UserManagerJob>();
builder.Services.AddScoped<IJob, CfbSpreadSchedulerJob>();
builder.Services.AddScoped<IJob, CfbRankingCaptureJob>();
builder.Services.AddScoped<IJob, CfbSpreadJob>();
builder.Services.AddScoped<IJob, CfbScoresJob>();
// MissingOddsJob runs these directly, so they're also registered as themselves.
builder.Services.AddScoped<NflSpreadJob>();
builder.Services.AddScoped<CfbSpreadJob>();
builder.Services.AddScoped<IJob, LeagueJuiceSchedulerJob>();
builder.Services.AddScoped<IJob, LeagueJuiceReminderJob>();
builder.Services.AddScoped<IJob, LeagueJuiceLockJob>();

// frizat-703.2: every scheduled job fails silently to admins otherwise — this is hooked to every
// job below (AddJobListener<JobFailureAlertListener>() with no matcher = Quartz's
// EverythingMatcher<JobKey>.AllJobs()), not bolted onto each job's own catch block, so a job that
// lets an exception propagate still alerts. No-ops (logged warning only) if
// DISCORD_ALERT_WEBHOOK_URL isn't set, e.g. in DEMO_MODE.
// Named (not typed) client: DiscordJobFailureNotifier is held for the process lifetime by the
// singleton JobFailureAlertListener below, so it resolves a fresh HttpClient per call via
// IHttpClientFactory instead of capturing one — see the notifier's own comment for why.
builder.Services.AddHttpClient(DiscordJobFailureNotifier.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddSingleton<IJobFailureNotifier, DiscordJobFailureNotifier>();

builder.Services.AddQuartz(q => {
    q.AddJobListener<JobFailureAlertListener>();

    // In DEMO_MODE/DEMO_REPLAY_MODE fire in 5s so seeding completes before e2e tests start;
    // otherwise fire 2 min after startup to avoid slowing cold boot.
    var userManagerDelay = seedsDemoData ? 5 : 120;
    q.ScheduleJob<UserManagerJob>(trigger => trigger
        .WithIdentity("User Manager")
        .WithDescription("Manages initial user admin (mark)")
        .StartAt(DateBuilder.FutureDate(userManagerDelay, IntervalUnit.Second))
    );

    // frizat: every job below this line pulls LIVE data from ESPN and writes it into the same
    // tables DemoDataSeeder owns — NflScoresJob in particular is scoped to the real current
    // season (control-table-driven, see NflScoresJob's own comment), which is exactly whatever
    // season the demo seeder fictionally populates. NflScores' unique
    // index is (Season, NflWeek, HomeTeam), not a real per-game key, so a live upsert doesn't even
    // reliably collide with the demo's row for the "same" game if the two sources disagree on
    // which team was home — it just adds a second, conflicting row instead. Confirmed in practice:
    // this is exactly what corrupted the local demo DB's NFL Week 18 data and leaderboard totals
    // over the course of a multi-day session with these crons left unguarded. None of these jobs
    // have any reason to run against a demo dataset that's supposed to be fully and only owned by
    // the seeder — skip all of them (both sports, symmetrically) when seeding demo data.
    //
    // /simplify: this guard's scope is broader than the ESPN-corruption story above describes —
    // LeagueJuiceSchedulerJob (real email) and UnconfirmedAccountCleanupJob (real account
    // deletion) are here too, for the same underlying reason stated more generally: nothing that
    // acts on real user data/identity, or sends a real external side effect, belongs running
    // against an ephemeral demo/replay stack — not just the ESPN-specific jobs below.
    if (!seedsDemoData)
    {
        // The database sleeps when idle and bills for the time it's awake (~5 min per wake), so every
        // daily job runs within a few minutes of 6am CST: one wake a day, not one per job.

        // NFL Spreads — frizat-pxy: NflSpreadJob has no fixed trigger of its own anymore.
        // NflSpreadSchedulerJob reads NflSeasonWeekConfig.SpreadLockDatetime and registers a precise
        // one-time trigger per upcoming week, replacing the old Thursday-2pm/Christmas-Eve crons
        // (superseded docs/plans/SPREAD_GRAB_PLAN.md heuristic).
        q.ScheduleJob<NflSpreadSchedulerJob>(trigger => trigger
            .WithIdentity("NFL Spread Scheduler Startup")
            .WithDescription("Registers per-week NFL spread-lock triggers from NflSeasonWeekConfig")
            .StartAt(DateBuilder.FutureDate(60, IntervalUnit.Second))
        );
        q.ScheduleCstCronJob<NflSpreadSchedulerJob>("NFL Spread Scheduler Daily", "Daily catch-up pass for NFL spread-lock triggers", "0 0 6 * * ?");

        // NFL Scores — one job, these fixed times as its triggers (see ScoresJobs). FinalScoresWatcher
        // also queues a run the moment an NFL game goes final, so results and money update right
        // after each game; these times are the full-season backstop.
        q.ScheduleCstCronJob<NflScoresJob>(ScoresJobs.Nfl, "Fetches and saves NFL final scores",
            ("NFL Scores Thu 10am", "Fetches NFL scores Thursday morning at 10am CST", "0 0 10 ? * THU"),
            ("NFL Scores Fri 1am", "Fetches NFL scores early Friday at 1am CST", "0 0 1 ? * FRI"),
            ("NFL Scores Sun 12:30pm", "Fetches NFL scores just before Sunday early games at 12:30pm CST", "0 30 12 ? * SUN"),
            ("NFL Scores Sun 4:30pm", "Fetches NFL scores during Sunday late games at 4:30pm CST", "0 30 16 ? * SUN"),
            ("NFL Scores Sun 7:40pm", "Fetches NFL scores during Sunday evening games at 7:40pm CST", "0 40 19 ? * SUN"),
            ("NFL Scores Mon 1am", "Fetches NFL scores early Monday after SNF at 1am CST", "0 0 1 ? * MON"),
            ("NFL Scores Tue 1am", "Fetches NFL scores early Tuesday after MNF at 1am CST", "0 0 1 ? * TUE"));

        // CFB Rankings — CFB-only, no NFL equivalent (rank/eligibility is a CFB-specific concept).
        // Captures the current week's ranks from that week's poll, not gated on that week's spread
        // lock like CfbSpreadJob's own (later) ranking capture is.
        q.ScheduleJob<CfbRankingCaptureJob>(trigger => trigger
            .WithIdentity("CFB Ranking Capture Startup")
            .WithDescription("Captures the current week's CFB AP rankings")
            .StartAt(DateBuilder.FutureDate(60, IntervalUnit.Second))
        );
        q.ScheduleCstCronJob<CfbRankingCaptureJob>("CFB Ranking Capture", "Captures the current week's CFB AP rankings from the new Monday poll", "0 0 5 ? * MON");
        // Daily catch-up, mirroring the spread schedulers' own daily pass below: a silently-failed
        // Monday run would otherwise leave IsLeagueEligible stale for a full week until the next
        // Monday. Also covers CFP committee rankings, which start replacing/supplementing the AP
        // poll from roughly week 9 on and are released Tuesdays, not Mondays — capturing daily
        // means we don't have to know exactly which day ESPN's curatedRank field updates on. The
        // job itself is a cheap no-op once a week's games are all final, so this costs nothing on
        // the other six days.
        q.ScheduleCstCronJob<CfbRankingCaptureJob>("CFB Ranking Capture Daily", "Daily catch-up pass for CFB rankings — covers a missed Monday run and CFP Tuesday releases", "0 1 6 * * ?");

        // CFB Spreads — mirrors NflSpreadSchedulerJob above exactly: CfbSpreadJob has no fixed trigger
        // of its own; CfbSpreadSchedulerJob reads CfbSeasonWeekConfig.SpreadLockDatetime and registers
        // a precise one-time trigger per upcoming week, with data-driven catch-up for past-due weeks.
        // Same daily cadence as NFL — previously CFB's catch-up only ran weekly (piggybacked on the
        // slate seeder), 7x less often than NFL for no sport-specific reason.
        q.ScheduleJob<CfbSpreadSchedulerJob>(trigger => trigger
            .WithIdentity("CFB Spread Scheduler Startup")
            .WithDescription("Registers per-week CFB spread-lock triggers from CfbSeasonWeekConfig")
            .StartAt(DateBuilder.FutureDate(60, IntervalUnit.Second))
        );
        q.ScheduleCstCronJob<CfbSpreadSchedulerJob>("CFB Spread Scheduler Daily", "Daily catch-up pass for CFB spread-lock triggers", "0 0 6 * * ?");

        // Missing odds, both sports: a game ESPN had no odds for when its week's spreads posted would
        // otherwise never get a line, so nobody could pick it. The spread job queues the hourly
        // looks itself, only while a game is missing (see MissingOddsJobs); these times just pick
        // that up again after a restart, and once a day.
        q.ScheduleMissingOddsJob<NflSpreadJob>(MissingOddsJobs.Nfl, "Adds spreads for this week's NFL games that had no odds yet; hourly only while one is missing");
        q.ScheduleMissingOddsJob<CfbSpreadJob>(MissingOddsJobs.Cfb, "Adds spreads for this week's CFB games that had no odds yet; hourly only while one is missing");

        // CFB Scores — Saturday noon, 4pm, 8pm, midnight CST + Sunday 6am/12:30pm/7:40pm + Monday
        // 6am/1am-Tue CST. A CFB slate's own window can span the whole week (its control-table row's
        // WeekStartDate/WeekEndDate), not just Saturday, so this needs the same Sunday/Monday coverage NFL already
        // has below for its Sunday late games + MNF — without it, a game that finishes Sunday
        // afternoon/evening or later sits unsynced until the following Saturday's noon run
        // (frizat-tf1: this is exactly what happened to a real user's CFB picks).
        //
        // frizat: that fix stopped at "Mon 6am" (overnight Sunday→Monday stragglers only) — it
        // never added NFL's own "Tue 1am" equivalent for an actual Monday-NIGHT kickoff. CFB does
        // have Monday night games (rarer than NFL's MNF, but real), and a live one running long
        // (confirmed: a real Week 1 2026 Monday-night game) had nothing scheduled to ever fetch
        // its final score — the next trigger wasn't until the following Saturday's slate, by which
        // point the app had already resolved "current slate" to the next week entirely.
        // Same shape as NFL Scores above: one job, FinalScoresWatcher queues runs as games end.
        q.ScheduleCstCronJob<CfbScoresJob>(ScoresJobs.Cfb, "Fetches and saves CFB final scores",
            ("CFB Scores Sat Noon", "Fetches CFB scores at Saturday noon kickoff window", "0 0 12 ? * SAT"),
            ("CFB Scores Sat 4pm", "Fetches CFB scores at Saturday afternoon kickoff window", "0 0 16 ? * SAT"),
            ("CFB Scores Sat 8pm", "Fetches CFB scores at Saturday evening kickoff window", "0 0 20 ? * SAT"),
            ("CFB Scores Sat Midnight", "Fetches CFB final scores late Saturday night", "0 0 0 ? * SUN"),
            ("CFB Scores Sun 6am", "Fetches CFB overnight final scores Sunday morning", "0 0 6 ? * SUN"),
            ("CFB Scores Sun 12:30pm", "Fetches CFB scores at Sunday early kickoff window", "0 30 12 ? * SUN"),
            ("CFB Scores Sun 7:40pm", "Fetches CFB scores at Sunday evening kickoff window", "0 40 19 ? * SUN"),
            ("CFB Scores Mon 6am", "Fetches CFB final scores that finished late Sunday night/Monday", "0 0 6 ? * MON"),
            ("CFB Scores Tue 1am", "Fetches CFB scores that finished late Monday night, mirrors NFL's post-MNF fetch", "0 0 1 ? * TUE"));

        // Week-result push notifications (frizat-tgk Phase 2): no separate guessed-time cron here
        // — NflScoresJob/CfbScoresJob already call IWeekResultNotificationService directly, right
        // after persisting new final scores, so the check is driven by real new data rather than
        // a hand-maintained schedule that would drift out of sync with the scores crons above.

        // League Juice reminder + auto-lock (frizat-ugs) — mirrors the spread schedulers above:
        // LeagueJuiceScheduleSource reads NflSeasonWeekConfig/CfbSeasonWeekConfig (never a
        // hardcoded season) and registers one-time reminder/lock triggers per league per season.
        // Inside this guard (not unconditional like the slate seeder) because
        // LeagueJuiceReminderJob sends a REAL email — must never fire against demo users.
        q.ScheduleJob<LeagueJuiceSchedulerJob>(trigger => trigger
            .WithIdentity("League Juice Scheduler Startup")
            .WithDescription("Registers per-league-season Juice reminder/lock triggers")
            .StartAt(DateBuilder.FutureDate(60, IntervalUnit.Second))
        );
        q.ScheduleCstCronJob<LeagueJuiceSchedulerJob>("League Juice Scheduler Daily", "Daily catch-up pass for Juice reminder/lock triggers", "0 0 6 * * ?");

        // frizat-o23 follow-up: unlike everything else in this guard, this job touches no live
        // ESPN/sport data at all — it's here purely so it never runs against the demo/replay
        // stack (DemoDataSeeder's seeded users are always EmailConfirmed=true anyway, so it
        // would be a no-op there, but there's no reason to run it against an ephemeral stack).
        // Daily, not hourly: an hourly sweep woke the database every hour for a job that almost
        // never has work.
        q.ScheduleCstCronJob<UnconfirmedAccountCleanupJob>("Unconfirmed Account Cleanup", "Daily: deletes accounts that never confirmed their email within 24h", "0 2 6 * * ?");
        q.ScheduleCstCronJob<DeadTokenCleanupJob>("Dead Token Cleanup", "Deletes revoked/expired refresh tokens and revoked league invite links", "0 3 6 * * ?");

        // frizat-hfv: prod's control tables against ESPN's real schedule, after the 6am spread
        // scheduler passes. Fails (and alerts) when a game would land outside its round.
        q.ScheduleCstCronJob<ScheduleCheckJob>("Schedule Check", "Daily: every upcoming postseason game on ESPN lands in exactly one control-table round", "0 4 6 * * ?");
    }
});


// Quartz.Extensions.Hosting allows you to fire background service that handles scheduler lifecycle
builder.Services.AddQuartzHostedService(options => {
    // when shutting down we want jobs to complete gracefully
    options.WaitForJobsToComplete = true;
});
#endregion

var app = builder.Build();

try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var pending = db.Database.GetPendingMigrations().ToList();

    if (app.Environment.IsDevelopment()) {
        // Local machine + demo stack: auto-apply for convenience, matches CLAUDE.md.
        if (pending.Count > 0)
            Log.Information("Applying {Count} pending migration(s): {Names}", pending.Count, pending);
        else
            Log.Information("Database is up to date, no migrations needed");
        db.Database.Migrate();
    } else if (pending.Count > 0) {
        // Deployed environments (Railway dev/prod): migrations are applied by the "DB Migrate"
        // GitHub Actions workflow (.github/workflows/migrate.yml) before this deploy is allowed
        // to happen at all (Railway's checkSuites gate blocks the deploy on that job failing).
        // Reaching pending migrations here means that gate was bypassed or the job never ran —
        // fail loudly instead of silently serving traffic against a stale schema, which is
        // exactly what happened silently for days before this check existed.
        Log.Fatal("{Count} pending migration(s) not applied: {Names}. The DB Migrate workflow " +
            "should have applied these before this deploy started — refusing to serve traffic " +
            "against a stale schema.", pending.Count, pending);
        throw new InvalidOperationException($"{pending.Count} pending migration(s) not applied: {string.Join(", ", pending)}");
    } else {
        Log.Information("Database is up to date, no migrations needed");
    }
}
catch (Exception ex)
{
    Log.Error(ex, "Error Upgrading DB");
    throw;
}

if (seedsDemoData)
{
    using var demoScope = app.Services.CreateScope();
    await demoScope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
}


// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseCors();

// Enable rate limiter middleware
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers(); // or map minimal

app.MapFallbackToFile("index.html");

app.Run();
