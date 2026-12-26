using System.Text.Json;
using System.Threading.Channels;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SudokuLib.Api.Host.Auth;
using SudokuLib.Api.Contracts;
using SudokuLib.Api.Services;
using SudokuLib.Interfaces;
using SudokuLib.Data;
using SudokuLib.Data.Import;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Host;

/// <summary>
/// HTTP surface over <see cref="PuzzleService"/> and friends. It owns no logic of its own: every
/// endpoint translates a request into a call on the Api layer and hands the result back.
/// </summary>
public class Program
{
    /// <summary>
    /// Origins the Vite dev servers run on. Both UIs proxy <c>/api</c> in development, so CORS is
    /// only needed when a UI is pointed at the host directly.
    /// </summary>
    private static readonly string[] DevOrigins =
    [
        "http://localhost:5173",    // ui-builder
        "http://localhost:5174",    // ui-app
    ];

    /// <summary>The rate limiting policy over the endpoints signing in has to reach first.</summary>
    private const string SignInPolicy = "sign-in";

    /// <summary>
    /// The policy over the endpoints that think rather than look something up: describing a board,
    /// solving one, asking for a hint. A signed-in player reaches these, so this is not about
    /// strangers — it is about the fact that a brute-force solve of a 5-cross costs real seconds of
    /// a four-core Pi shared with two other services, and a client in a loop should not be able to
    /// take it.
    /// </summary>
    private const string ComputePolicy = "compute";

    /// <summary>
    /// The policy over keeping a scanned puzzle, which spends a solution count and a human solve and
    /// is the one player write that adds a puzzle. A scan screen re-submitting every frame would
    /// spend one per frame, so this is tighter than <see cref="ComputePolicy"/>; the per-player cap
    /// on new puzzles a day is <see cref="ScanLibrary.MaxNewPerDay"/>, where the player is known.
    /// </summary>
    private const string ScanPolicy = "scan";

    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // The geometry catalogue and the solver pool are process-wide caches: geometries never
        // change, and solvers are expensive to build and safe to reuse one request at a time
        builder.Services.AddSingleton<GeometryCatalog>();
        builder.Services.AddSingleton<SolverPool>();

        // Measured before the puzzle is stored, wanted after: the builder rates a draft, and the
        // rating has to survive the trip to Save. Process-wide because the two requests are
        // unrelated, and registered before PuzzleService so it is what gets injected.
        builder.Services.AddSingleton<RatingMemo>();
        builder.Services.AddSingleton<PuzzleService>();
        builder.Services.AddSingleton<AnalysisJobQueue>();
        builder.Services.AddSingleton<BuildJobQueue>();
        builder.Services.AddSingleton<TechniqueLibrary>();

        // One rating pass for the whole process. It runs for as long as it takes — days, over three
        // million puzzles — and makes its own scopes, one per batch.
        builder.Services.AddSingleton<RatingRunner>();

        // One generating run for the whole process, and it takes every core: a second would compete
        // with the first for them and neither would finish sooner. Scopes its own stores, one per
        // puzzle it keeps.
        builder.Services.AddSingleton<GenerationRunner>();

        // The store is per request, like every DbContext. PuzzleLibrary holds one, so it is too.
        builder.Services.AddDbContext<PuzzleDbContext>(options => options
            .UseSqlite(PuzzleDatabase.ConnectionString(DatabasePath(builder.Configuration)))
            .AddInterceptors(PuzzleDatabase.Interceptors));

        // The second file: who plays here and what they have solved. Separate because the corpus is
        // shipped from the development machine and replaces what is on the Pi, and a record of
        // solves is the one thing in the store that cannot be computed again.
        builder.Services.AddDbContext<UserDbContext>(options => options
            .UseSqlite(PuzzleDatabase.ConnectionString(UserDatabasePath(builder.Configuration)))
            .AddInterceptors(PuzzleDatabase.Interceptors));

        builder.Services.AddScoped<PuzzleLibrary>();
        builder.Services.AddScoped<PlayerLibrary>();
        builder.Services.AddScoped<FriendLibrary>();
        builder.Services.AddScoped<ScanLibrary>();

        // Games two friends play together. The board is a row, like everything else a player has;
        // who is watching it and the line its writes queue in are the process's, because the two
        // players arrive on different connections and have to meet somewhere.
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<CoopHub>();
        builder.Services.AddScoped<CoopLibrary>();

        // Duels: two friends racing on one puzzle, each on a board of their own. The same split as
        // a game together — the duel is a row, who is watching it is the process's.
        builder.Services.AddSingleton<DuelHub>();
        builder.Services.AddScoped<DuelLibrary>();
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<AccountEditor>();

        AddMailSender(builder);
        AddAuthentication(builder);

        builder.Services.AddScoped<LibraryEditor>();
        builder.Services.AddScoped<LabelEditor>();
        builder.Services.AddScoped<MembershipEditor>();
        builder.Services.AddScoped<GeometryEditor>();

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        });

        // AllowCredentials, and therefore named origins rather than any: the session travels as a
        // cookie, and a browser will not send one cross-origin unless the policy says so. The two
        // are mutually exclusive in the framework, which is it enforcing something true — a policy
        // that accepted credentials from anywhere would be an invitation to every other site the
        // player has open. In the deployment this matters to nobody: both UIs are served from the
        // same origin as the API and no preflight ever happens.
        builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
            policy.WithOrigins(DevOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

        builder.Services.AddProblemDetails();

        var app = builder.Build();

        PrepareStore(app);
        ReportMailSender(app);
        ReportAuthentication(app);

        // First, because everything after it may ask what scheme the request arrived on.
        //
        // Behind the tunnel the answer is not the socket's: cloudflared terminates TLS at the edge
        // and speaks plain http to this container, so Request.IsHttps is false on a request the
        // player made over https. That matters for exactly one thing and it is not cosmetic - it is
        // what decides whether the session cookie is marked Secure, and getting it wrong drops that
        // attribute on the one deployment where the cookie crosses the internet.
        //
        // Only the scheme is honoured. X-Forwarded-For is deliberately left alone: the rate limiter
        // keys on CF-Connecting-IP and explains its own trust, and processing a second, spoofable
        // source of the same fact would only add a way to be somebody else. The known-proxy list is
        // cleared because the request arrives from the compose network rather than from loopback,
        // and the default list would refuse it; the worst a forged header buys is a cookie marked
        // Secure on a connection that was not, which inconveniences nobody but its sender.
        var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto };

        forwarded.KnownIPNetworks.Clear();
        forwarded.KnownProxies.Clear();

        app.UseForwardedHeaders(forwarded);

        app.UseExceptionHandler(HandleExceptions);

        // In front of everything, because a file is not an endpoint: what the two apps are made of
        // is the same to everybody, and every request they then make goes through the gate below
        // like any other. Does nothing when there are no built apps in the image, which is every
        // development machine.
        app.UseFrontEnds();

        // Explicitly, and here, because the gate that follows needs an endpoint to ask about: the
        // surface an endpoint declares is metadata on the route, and there is no route match until
        // this has run. CORS goes in front of it so that a preflight is answered rather than
        // refused — a browser sends one without credentials by definition.
        app.UseRouting();
        app.UseCors();
        app.UseRateLimiter();
        app.UseSurfaces();

        MapEndpoints(app);

        // Last, so that a path is only treated as a route inside a single-page app once nothing
        // real has claimed it.
        app.MapFrontEndFallbacks();

        app.Run();
    }

    /// <summary>
    /// Registers what the gates need, and refuses to start on a combination that would be open
    /// without meaning to be.
    /// <para>
    /// The validation is why this happens here rather than at the first request: a bypass left on in
    /// a deployment is not a thing to discover from a log line nobody read, so the host does not come
    /// up at all. See <see cref="AuthOptions.Validate"/>.
    /// </para>
    /// </summary>
    private static void AddAuthentication(WebApplicationBuilder builder)
    {
        var options = AuthOptions.Read(builder.Configuration);

        options.Validate(builder.Environment);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<AccessVerifier>();
        builder.Services.AddHttpClient(nameof(AccessVerifier));

        builder.Services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // Per caller, and only over signing in. The per-address limit that stops somebody
            // working through one mailbox is in AuthService, where the address is known; this is the
            // one that stops a single source asking about a thousand addresses, and it has to live
            // out here because the body has not been read yet.
            //
            // Cloudflare enforces the same shape at the edge, which is what saves the Pi seeing the
            // requests at all. Both, because the edge rule is not in force for anything that reaches
            // the container without going through the tunnel.
            limiter.AddPolicy(SignInPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                Caller(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromHours(1),

                    // Refused rather than held: a client waiting on a queue slot for up to an hour
                    // is a client that has hung, and the answer it is waiting for is no.
                    QueueLimit = 0
                }));

            // Generous, because the builder asks for several of these every time somebody presses
            // Check and a limit that interrupts ordinary authoring would be a worse bug than the one
            // it prevents. It is a ceiling on a runaway client, not a quota.
            limiter.AddPolicy(ComputePolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                Caller(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 120,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));

            // Room for somebody working through a book of puzzles with a phone, and none for a loop.
            limiter.AddPolicy(ScanPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                Caller(context),
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 60,
                    Window = TimeSpan.FromHours(1),
                    QueueLimit = 0
                }));
        });
    }

    /// <summary>
    /// Who a rate limit is counted against.
    /// <para>
    /// <c>CF-Connecting-IP</c> first, because in the deployment every request arrives from
    /// <c>cloudflared</c> on the same machine: the socket address is one value for the whole
    /// internet, and a limit counted on it would be a global limit that the first person to ask for
    /// a code uses up for everybody. The header is only as trustworthy as whoever can reach the
    /// port, which in the deployment is the tunnel. That is the right trade here — the worst a
    /// spoofed header buys is the limit this host was going to apply anyway, and the edge rule is
    /// what covers the same endpoint from outside.
    /// </para>
    /// </summary>
    private static string Caller(HttpContext context) =>
        context.Request.Headers["CF-Connecting-IP"].ToString() is { Length: > 0 } forwarded
            ? forwarded
            : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>
    /// Says on the way up what this installation accepts as proof, in the same spirit as
    /// <see cref="ReportMailSender"/>: the dangerous configurations are the quiet ones.
    /// </summary>
    private static void ReportAuthentication(WebApplication app)
    {
        var options = app.Services.GetRequiredService<AuthOptions>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(Program));

        if (options.AdminBypass)
            log.LogWarning("Auth:AdminBypass is on: every caller is an administrator on every " +
                           "endpoint that writes the corpus. This host refuses to start with it " +
                           "set outside the Development environment.");

        if (options.PlayerBypass)
            log.LogWarning("Auth:PlayerBypass is on: an X-Player header is accepted instead of a " +
                           "session, so a caller is whoever they say they are.");

        if (options.AccessConfigured)
            log.LogInformation("The admin surface is behind Cloudflare Access: issuer {Issuer}, " +
                               "audience {Audience}, {Tokens} service token(s) accepted.",
                options.Issuer, options.AccessAudience, options.ServiceTokens.Count);
        else if (!options.AdminBypass)
            log.LogWarning("No Cloudflare Access is configured (Auth:Access:Team and " +
                           "Auth:Access:Audience), so nothing can prove it is an administrator and " +
                           "the admin surface refuses everybody. The player surface is unaffected. " +
                           "Administer this installation with the multisudoku command line until " +
                           "that is set.");
    }

    /// <summary>
    /// Chooses how a one-time code leaves the machine: the provider when a key is configured, and
    /// the log when none is.
    /// <para>
    /// Falling back rather than refusing to start, because a development machine has no key and
    /// should not need one. The cost is that an installation whose key is missing looks healthy
    /// while mailing nobody, which is why the choice is written to the log on the way up — see
    /// <see cref="ReportMailSender"/>.
    /// </para>
    /// </summary>
    private static void AddMailSender(WebApplicationBuilder builder)
    {
        var options = new MailOptions(
            builder.Configuration["Mail:ApiKey"],
            builder.Configuration["Mail:From"] ?? "",
            builder.Configuration["Mail:FromName"] ?? "MultiSudoku");

        builder.Services.AddSingleton(options);

        if (options.IsConfigured)
            builder.Services.AddHttpClient<IMailSender, BrevoMailSender>();
        else
            builder.Services.AddSingleton<IMailSender, LoggingMailSender>();
    }

    /// <summary>
    /// Says on the way up whether codes will actually be sent.
    /// <para>
    /// A deployment that cannot mail anybody is a deployment nobody can sign in to, and the symptom
    /// — a code that never arrives — is indistinguishable from a slow provider or a spam folder. It
    /// belongs on the first line of the log rather than in a support conversation.
    /// </para>
    /// </summary>
    private static void ReportMailSender(WebApplication app)
    {
        var options = app.Services.GetRequiredService<MailOptions>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(Program));

        if (options.IsConfigured)
            log.LogInformation("One-time codes will be sent from {From} through the mail provider.", options.FromAddress);
        else
            log.LogWarning("No mail provider is configured (Mail:ApiKey and Mail:From). One-time " +
                           "codes will be written to this log instead of being sent, which is right " +
                           "for development and wrong for anything anybody else can reach.");
    }

    /// <summary>
    /// The database file: <c>Store:Path</c> from configuration, else the
    /// <c>MULTISUDOKU_DB</c> environment variable, else <c>data/</c> at the repository root.
    /// </summary>
    private static string DatabasePath(IConfiguration configuration) =>
        configuration["Store:Path"] is { Length: > 0 } configured
            ? Path.GetFullPath(configured)
            : PuzzleDatabase.ResolvePath();

    /// <summary>
    /// The user database file: <c>Store:UserPath</c> from configuration, else the
    /// <c>MULTISUDOKU_USER_DB</c> environment variable, else <c>data/</c> at the repository root.
    /// </summary>
    private static string UserDatabasePath(IConfiguration configuration) =>
        configuration["Store:UserPath"] is { Length: > 0 } configured
            ? Path.GetFullPath(configured)
            : UserDatabase.ResolvePath();

    /// <summary>
    /// Brings the database up to the current schema and makes sure it has something in it.
    /// <para>
    /// Migrating and seeding on start is safe because there is one instance of this host — a single
    /// Pi — and would need rethinking the moment that stops being true.
    /// </para>
    /// <para>
    /// Importing on start is a convenience rather than the design: the store is filled by
    /// <c>multisudoku import</c>, and a deployment has no <c>Resources</c> directory to import from.
    /// It exists so that a fresh clone still answers with puzzles when someone runs
    /// <c>run_player.ps1</c>, and can be turned off with <c>Store:ImportWhenEmpty</c>.
    /// </para>
    /// </summary>
    private static void PrepareStore(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<PuzzleDbContext>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(Program));

        context.Database.Migrate();
        CatalogueSeed.ApplyAsync(context).GetAwaiter().GetResult();

        // The two stores have their own schemas and their own migration histories, in their own
        // files, so each is brought up on its own. A user store starts with no players: they are
        // added through Accounts or `multisudoku accounts`.
        var userContext = scope.ServiceProvider.GetRequiredService<UserDbContext>();

        userContext.Database.Migrate();

        // Catches the user store up on the puzzles behind solves recorded before it kept copies of
        // them. Here rather than on the read path because it is the one place both stores are open
        // with nobody waiting, and because it has to happen while the corpus still has the puzzle:
        // after that, the grid is gone for good. Does nothing once every solve has its copy.
        int copied = scope.ServiceProvider.GetRequiredService<PlayerLibrary>()
            .RememberSolvedPuzzlesAsync().GetAwaiter().GetResult();

        if (copied > 0)
            log.LogInformation("Kept a copy of {Count} solved puzzles in the user store.", copied);

        // a geometry row of a kind this build can materialise becomes usable without a deploy
        var added = scope.ServiceProvider.GetRequiredService<GeometryCatalog>()
            .RegisterKnown(context.Geometries.ToList());

        if (added.Count > 0)
            log.LogInformation("Registered {Count} geometries from the database: {Ids}", added.Count, string.Join(", ", added));

        if (context.Puzzles.Any() || !app.Configuration.GetValue("Store:ImportWhenEmpty", true))
            return;

        var reports = CorpusCatalogue
            .ImportAsync(context, CorpusCatalogue.Default)
            .GetAwaiter().GetResult();

        int imported = reports.Sum(r => r.Added);
        if (imported > 0)
            log.LogInformation("Store was empty; imported {Count} puzzles from the bundled corpora. " +
                               "Run 'multisudoku rate' to measure their difficulty.", imported);
        else
            log.LogWarning("Store is empty and no bundled corpus could be read. " +
                           "Run 'multisudoku import' against {Path}.", context.Database.GetDbConnection().DataSource);
    }

    /// <summary>
    /// Turns the exceptions the core and the Api layer throw into the status codes a client
    /// expects, rather than letting everything surface as a 500.
    /// </summary>
    private static void HandleExceptions(IApplicationBuilder handler) => handler.Run(async context =>
    {
        var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        var exception = feature?.Error;

        (int status, string title) = exception switch
        {
            KeyNotFoundException => (StatusCodes.Status404NotFound, "Not found"),
            ArgumentException => (StatusCodes.Status400BadRequest, "Invalid request"),
            InvalidOperationException => (StatusCodes.Status409Conflict, "Cannot be done"),
            NotImplementedException => (StatusCodes.Status501NotImplemented, "Not implemented"),
            _ => (StatusCodes.Status500InternalServerError, "Unexpected error")
        };

        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            title,
            status,
            detail = exception?.Message
        }));
    });

    private static void MapEndpoints(WebApplication app)
    {
        // Three groups rather than one, because the API has two halves with opposite requirements
        // and protecting them the same way is the mistake worth designing out. What an endpoint is
        // protected by is now which group it was added to, and there is no fourth option: mapping
        // something straight onto the app under /api is the one way to write an unprotected
        // endpoint, and TestSurfaces walks every route the host maps and fails when one has no
        // surface. See Auth/Surfaces.cs.
        var anyone = app.MapPublic();
        var player = app.MapPlayer();
        var admin = app.MapAdmin();

        // Also says how this installation expects somebody to become a player, because the app has
        // to know before it can render anything: a sign-in screen against a household machine that
        // accepts a chosen name would be a wall with no door, and a list of names against a
        // published host would be a control that cannot work. The alternative is for the client to
        // infer it from a 401, which is guessing about configuration from an error.
        //
        // It is public, and safe to be: on a published host the answer is always the same one.
        //
        // `environment` is here so that a client can say which backend it reached. It cannot work
        // that out for itself: both dev servers proxy /api to whatever they were pointed at, so the
        // page is always same-origin and the url says nothing about where the answers come from —
        // which is how you end up debugging against the Pi's data believing it is yours. The
        // deployment pins ASPNETCORE_ENVIRONMENT to Production in docker-compose.yml, so anything
        // else is a host somebody started by hand, and the player badges it.
        anyone.MapGet("/health", (AuthOptions auth, IHostEnvironment host) => Results.Ok(new
        {
            status = "ok",
            signIn = auth.PlayerBypass ? "choose" : "code",
            environment = host.EnvironmentName
        }));

        // ---- signing in -----------------------------------------------------------------------
        // The two endpoints that cannot need a session — nobody has one yet — and are therefore the
        // only public surface besides health. Both are rate limited, because both are reachable by
        // anybody and one of them spends money on mail.

        var signIn = anyone.MapGroup("/auth").RequireRateLimiting(SignInPolicy);

        // Always 204, whatever happened. Whether the address exists, whether anybody invited it and
        // whether it has asked too often are all the same answer, because an endpoint that tells
        // them apart is a way to find out who plays here by typing addresses at it.
        signIn.MapPost("/request", async (
            SignInRequestDto request, AuthService service, CancellationToken token) =>
        {
            await service.RequestCodeAsync(request.Email, token);
            return Results.NoContent();
        });

        // The one response that ever carries a token. The cookie is set here as well, so a browser
        // never has to handle it; a client that is not a browser reads it out of the body and sends
        // it back as a bearer token.
        signIn.MapPost("/verify", async (
            VerifyRequestDto request, AuthService service, HttpContext context, CancellationToken token) =>
        {
            var session = await service.VerifyAsync(
                request with { Device = request.Device ?? SessionCookie.DescribeDevice(context.Request) },
                token);

            SessionCookie.Write(context, session.Token, session.ExpiresAt);

            return Results.Ok(session);
        });

        // ---- the session itself ----------------------------------------------------------------
        // On the player surface rather than the public one, because every one of these is a question
        // about a session and a request carrying none has no answer. /me replying 401 is not an error
        // case: it is how a client asks whether it is signed in.

        var signedIn = player.MapGroup("/auth");

        // Both halves, because neither is enough: the row is revoked so a bearer token that was
        // copied somewhere stops working, and the cookie is cleared so the browser stops sending one.
        signedIn.MapPost("/logout", async (
            AuthService service, HttpContext context, CancellationToken token) =>
        {
            await service.SignOutAsync(SessionCookie.Read(context.Request), token);
            SessionCookie.Clear(context);

            return Results.NoContent();
        });

        // Nullable, and 401 when it is null, although the gate has already let this through. An
        // administrator behind Access reaches the player surface without being a session, and these
        // three are the endpoints where that is not an identity but the subject.
        signedIn.MapGet("/me", async (
            CurrentPlayer? current, PlayerLibrary players, CancellationToken token) =>
        {
            if (current is null)
                return Results.Unauthorized();

            var found = await players.FindPlayerAsync(current.Id, token);

            return found is null ? Results.Unauthorized() : Results.Ok(found);
        });

        signedIn.MapGet("/sessions", async (
            CurrentPlayer? current, AuthService service, CancellationToken token) =>
            current?.SessionId is null
                ? Results.Unauthorized()
                : Results.Ok(await service.GetDevicesAsync(current.Id, current.SessionId.Value, token)));

        // Somebody else's session id finds nothing rather than revoking it: the lookup is by id and
        // player together, which is what makes a small number safe to have in a url.
        signedIn.MapDelete("/sessions/{id:int}", async (
            int id, CurrentPlayer? current, AuthService service, HttpContext context,
            CancellationToken token) =>
        {
            if (current is null)
                return Results.Unauthorized();

            await service.RevokeAsync(current.Id, id, token);

            // signing out the device that is asking should also stop its browser sending the cookie
            if (current.SessionId == id)
                SessionCookie.Clear(context);

            return Results.NoContent();
        });

        // ---- accounts -------------------------------------------------------------------------
        // The same rows as /players, seen from the other side: who may sign in, with what address,
        // and what they are allowed to do. A separate resource because it answers to somebody else
        // — /players is what the player app shows, and this is the administration screen.
        //
        // On the admin surface, which it earns twice over: it decides who may sign in at all, and it
        // can make an administrator. It was the most dangerous thing in the application for as long
        // as anybody could reach it.

        var accounts = admin.MapGroup("/accounts");

        accounts.MapGet("/", (AccountEditor editor, CancellationToken token) =>
            editor.GetAccountsAsync(token));

        // With an address they can sign in; without one this is a household player of the kind an
        // installation starts with. Both through one endpoint, because they are one row.
        accounts.MapPost("/", (
            AccountRequestDto request, AccountEditor editor, CancellationToken token) =>
            editor.CreateAsync(request, token));

        // PATCH rather than PUT: a screen that changes one thing sends one thing, and a full
        // replacement would make every edit a chance to write back a stale copy of everything else.
        accounts.MapPatch("/{id}", (
            string id, AccountUpdateDto request, AccountEditor editor, CancellationToken token) =>
            editor.UpdateAsync(id, request, token));

        // ---- geometries -------------------------------------------------------------------

        player.MapGet("/geometries", (GeometryCatalog catalog) => catalog.GetSummaries());

        // before the {id} route, so the literal segment wins. How many puzzles are laid out on each
        // composed shape, which is what says whether it can still be changed or deleted.
        admin.MapGet("/geometries/usage", (GeometryEditor editor, CancellationToken token) =>
            editor.GetUsageAsync(token));

        player.MapGet("/geometries/{id}", (string id, GeometryCatalog catalog) => catalog.GetGeometry(id));

        // A shape composed of several grids, stored under a name and offered from here on. Posting
        // a geometry rather than a puzzle: what the shape editor makes is a figure to lay puzzles
        // out on, and no puzzle is created by saving one.
        admin.MapPost("/geometries", (
            ComposedShapeRequestDto request, GeometryEditor editor, CancellationToken token) =>
            editor.ComposeAsync(request, token));

        // Renames a shape, and only that. The one edit allowed on every shape there is, the
        // built-in ones included: a figure is what the solution is tested against, and what it is
        // called is nobody's business but the user's. PATCH rather than PUT for the same reason a
        // collection's rename is one — it changes a label, not the thing.
        admin.MapPatch("/geometries/{id}", (
            string id, GeometryLabelRequestDto request, GeometryEditor editor, CancellationToken token) =>
            editor.RenameAsync(id, request, token));

        // Changes a shape nothing is laid out on yet — its figure, its name, its short name. The id
        // does not change, the same way renaming a collection keeps its id. Refused once puzzles
        // exist, because moving a grid re-numbers every cell they are written in terms of.
        admin.MapPut("/geometries/{id}", (
            string id, ComposedShapeRequestDto request, GeometryEditor editor, CancellationToken token) =>
            editor.UpdateAsync(id, request, token));

        // Only a shape somebody composed, and only while nothing is stored against it: a puzzle is
        // a value string that means nothing without its geometry.
        admin.MapDelete("/geometries/{id}", async (
            string id, GeometryEditor editor, CancellationToken token) =>
        {
            await editor.DeleteAsync(id, token);
            return Results.NoContent();
        });

        // ---- puzzles ----------------------------------------------------------------------

        // Describes a puzzle: fills in candidates and reports the solution state. POST rather than
        // GET because a 5-cross value string is 369 characters and belongs in a body
        player.MapPost("/puzzles", (PuzzleRequestDto request, PuzzleService puzzles) =>
            puzzles.Describe(request))
            .RequireRateLimiting(ComputePolicy);

        player.MapPost("/puzzles/solve", (PuzzleRequestDto request, PuzzleService puzzles, int? maxSolutions) =>
            puzzles.Solve(request, maxSolutions ?? 2))
            .RequireRateLimiting(ComputePolicy);

        // Adds clues until the puzzle has exactly one solution, preferring the cells the caller
        // named. A job rather than an inline answer: tightening a nearly-proper puzzle is quick, but
        // building one up from an empty board has no bound on it, and the point of a job here is
        // that it can be stopped.
        admin.MapPost("/puzzles/build", (BuildRequestDto request, BuildJobQueue jobs) =>
        {
            var job = jobs.Start(request);
            return Results.Accepted($"/api/builds/{job.Id}", job);
        });

        admin.MapGet("/builds/{id}", (string id, BuildJobQueue jobs) =>
        {
            var job = jobs.Get(id);
            return job is null ? Results.NotFound() : Results.Ok(job);
        });

        // Stops a build. The generator checks the token between attempts, so this is a real stop
        // rather than a client that has looked away — which is the whole reason building became a
        // job. The job reports Cancelled once the work notices; the answer comes back as it stands.
        admin.MapDelete("/builds/{id}", (string id, BuildJobQueue jobs) =>
        {
            var job = jobs.Cancel(id);
            return job is null ? Results.NotFound() : Results.Ok(job);
        });

        player.MapPost("/puzzles/hint", (HintRequestDto request, PuzzleService puzzles) =>
        {
            var hint = puzzles.Hint(request);
            return hint is null ? Results.NoContent() : Results.Ok(hint);
        })
        .RequireRateLimiting(ComputePolicy);

        // ---- analysis (slow, runs as a job) ------------------------------------------------

        admin.MapPost("/analysis", (PuzzleRequestDto request, AnalysisJobQueue jobs) =>
        {
            var job = jobs.Start(request);
            return Results.Accepted($"/api/analysis/{job.Id}", job);
        });

        admin.MapGet("/analysis", (AnalysisJobQueue jobs) => jobs.GetAll());

        admin.MapGet("/analysis/{id}", (string id, AnalysisJobQueue jobs) =>
        {
            var job = jobs.Get(id);
            return job is null ? Results.NotFound() : Results.Ok(job);
        });

        // ---- the stored puzzles ---------------------------------------------------------------
        // A puzzle is addressed by its own id rather than by a collection and an index, so a link
        // keeps meaning the same puzzle after a corpus is re-imported. Collection is a filter now.

        player.MapGet("/collections", (PuzzleLibrary library, CancellationToken token) =>
            library.GetCollectionsAsync(token));

        // Only a collection the user owns can be changed. One an importer owns is refused with a
        // 409, because the next import would undo a rename anyway.
        admin.MapPost("/collections", (CollectionRequestDto request, LibraryEditor editor, CancellationToken token) =>
            editor.CreateCollectionAsync(request, token));

        admin.MapPatch("/collections/{id}", (string id, CollectionRequestDto request, LibraryEditor editor, CancellationToken token) =>
            editor.RenameCollectionAsync(id, request, token));

        admin.MapDelete("/collections/{id}", async (string id, LibraryEditor editor, CancellationToken token) =>
        {
            await editor.DeleteCollectionAsync(id, token);
            return Results.NoContent();
        });

        // Saving into a collection rather than posting a puzzle on its own: a stored puzzle always
        // belongs somewhere, and the collection is what decides whether saving is allowed at all.
        admin.MapPost("/collections/{id}/puzzles", (string id, SavePuzzleRequestDto request, LibraryEditor editor, CancellationToken token) =>
            editor.SavePuzzleAsync(id, request, cancellationToken: token));

        // Moves puzzles into this collection out of another one, or copies them in. A collection is
        // not a folder — membership is many-to-many — so this is two edits to the membership table
        // and none to any puzzle: nothing about identity, rating or label changes.
        //
        // The target is the route's collection because that is the thing being added to, and it is
        // the one that has to be writable. Which collection they are coming out of is in the body,
        // with either the ids or the filter that picks them.
        admin.MapPost("/collections/{id}/members", (
            string id, MovePuzzlesRequestDto request, MembershipEditor members, CancellationToken token) =>
            members.MoveAsync(id, request, token));

        // What the puzzles of a collection are called, and what is available under each name. The
        // read half of the two below, and on the player surface because it is what a dated series
        // is browsed by: which days exist, and which difficulties each day actually holds.
        player.MapGet("/collections/{id}/labels", (
            string id, PuzzleLibrary library, CancellationToken token) =>
            library.GetLabelsAsync(id, token));

        // Names the puzzles of a collection that nobody has named yet, as a run of dates. The whole
        // collection rather than a filtered view of it: a series with gaps cut through it is not a
        // series, and the puzzles that already have a name are what it works around.
        admin.MapPost("/collections/{id}/labels", (
            string id, LabelSeriesRequestDto request, LabelEditor labels, CancellationToken token) =>
            labels.ApplySeriesAsync(id, request, token));

        // And takes them away again, over whatever the listing is currently showing — which is why
        // this one takes the filter and the naming above does not. Undoing is a correction, and what
        // you can see is what you meant.
        admin.MapDelete("/collections/{id}/labels", (
            LabelEditor labels,
            CancellationToken token,
            string id,
            string? geometry,
            string? difficulty,
            int? minTotalScore,
            int? maxTotalScore,
            string? sort) =>
            labels.ClearAsync(new PuzzleFilterDto(
                CollectionId: id,
                GeometryId: geometry,
                Difficulty: difficulty,
                MinTotalScore: minTotalScore,
                MaxTotalScore: maxTotalScore,
                Sort: sort), token));

        // minTotalScore/maxTotalScore rather than a bare min/max: the metrics carry a MaxScore of
        // their own, which is the hardest single technique and not the ceiling of anything.
        //
        // sort/desc order the page. A key over a rating narrows it to the puzzles that have one, so
        // the total comes back narrowed too rather than counting rows the page cannot reach.
        player.MapGet("/puzzles", (
            PuzzleLibrary library,
            CancellationToken token,
            string? collection,
            string? type,
            string? geometry,
            string? difficulty,
            string? label,
            int? minTotalScore,
            int? maxTotalScore,
            int? page,
            int? pageSize,
            string? sort,
            bool? desc) =>
            library.ListAsync(new PuzzleFilterDto(
                CollectionId: collection,
                PuzzleTypeId: type,
                GeometryId: geometry,
                Difficulty: difficulty,
                MinTotalScore: minTotalScore,
                MaxTotalScore: maxTotalScore,
                Page: page ?? 1,
                PageSize: pageSize ?? 50,
                Sort: sort,
                Descending: desc ?? false,
                Label: label), token));

        // before the {id} route, so the literal segment wins
        //
        // `unsolvedBy` and `exclude` are the two halves of "one I have not had". They are separate
        // because they are known in different places: what a player has *finished* is a row in the
        // user store, which this host can look up from an id, and what they are *part-way through*
        // is in their browser and nowhere else, so it has to be sent. Composed here rather than
        // inside PuzzleLibrary, which reads one store on purpose — PlayerLibrary is the only class
        // that spans both, and it answers this with one column of one table.
        player.MapGet("/puzzles/random", async (
            PuzzleLibrary library,
            PlayerLibrary players,
            FriendLibrary friends,
            CurrentPlayer? current,
            CancellationToken token,
            string? collection,
            string? type,
            string? geometry,
            string? difficulty,
            string? label,
            string? unsolvedBy,
            string? exclude,
            string? learning,
            string? known,
            int? minTotalScore,
            int? maxTotalScore) =>
        {
            var skip = new HashSet<string>(Split(exclude), StringComparer.Ordinal);

            // Somebody's solves, read to be subtracted — which is still reading them, so it is held
            // to the same rule as the results endpoint: your own, or a friend's.
            if (!string.IsNullOrWhiteSpace(unsolvedBy))
            {
                if (await NotInYourCircle(current, unsolvedBy, friends, "draw around those solves", token) is { } refusal)
                    return refusal;

                skip.UnionWith(await players.GetSolvedPuzzleIdsAsync(unsolvedBy, token));
            }

            // Teaching mode's draw. Both lists come from the client because both are facts about a
            // player rather than about the store: what they came to practise, and what they have
            // said they already know. Split the same way as `exclude`, so one comma rule covers
            // every list this host takes.
            var learn = Split(learning);
            var have = Split(known);

            var puzzle = await library.RandomAsync(new PuzzleFilterDto(
                CollectionId: collection,
                PuzzleTypeId: type,
                GeometryId: geometry,
                Difficulty: difficulty,
                MinTotalScore: minTotalScore,
                MaxTotalScore: maxTotalScore,
                Label: label,
                ExcludePuzzleIds: skip.Count == 0 ? null : skip,
                LearningSlugs: learn.Length == 0 ? null : learn,
                KnownSlugs: have.Length == 0 ? null : have), token);

            return puzzle is null ? Results.NoContent() : Results.Ok(puzzle);
        });

        // The corpus first, and then the puzzles players have scanned, which live in the other file
        // and are puzzles like any other once kept: this is what lets one be opened, saved and
        // resumed by id. A scan is called what the caller named it, if they scanned it themselves.
        player.MapGet("/puzzles/{id}", async (
            string id, PuzzleLibrary library, ScanLibrary scans, CurrentPlayer? current, CancellationToken token) =>
        {
            var puzzle = await library.FindAsync(id, token) ?? await scans.FindAsync(id, current?.Id, token);
            return puzzle is null ? Results.NotFound() : Results.Ok(puzzle);
        });

        // Names a puzzle, or clears the name. Allowed on an imported puzzle too, unlike a rename of
        // its collection: the label is a column nothing but a person writes, so there is no import
        // to undo it — and it is not part of the content hash, so the id and the ratings stand.
        admin.MapPatch("/puzzles/{id}", (
            string id, PuzzleLabelRequestDto request, LibraryEditor editor, CancellationToken token) =>
            editor.SetLabelAsync(id, request, token));

        // Deletes the puzzle itself, not a membership: its ratings and its place in every collection
        // go with it. Refused for a puzzle an importer owns, which the next import would restore.
        admin.MapDelete("/puzzles/{id}", async (string id, LibraryEditor editor, CancellationToken token) =>
        {
            await editor.DeletePuzzleAsync(id, token);
            return Results.NoContent();
        });

        // Measures a stored puzzle and keeps the answer, so it leaves the rating queue and shows a
        // difficulty everywhere it is listed. Started as a job for the same reason /analysis is: a
        // 5-cross human solve can take half a minute.
        admin.MapPost("/puzzles/{id}/rating", async (
            string id,
            AnalysisJobQueue jobs,
            PuzzleLibrary library,
            IServiceScopeFactory scopes,
            CancellationToken token) =>
        {
            // Fail on an unknown id now, while the caller is still listening. Starting a job that
            // is certain to fail would answer 202 and report the mistake only to whoever polls.
            if (await library.FindAsync(id, token) is null)
                return Results.NotFound();

            // The job outlives the request, so it cannot borrow the request's scope and the
            // DbContext in it. It opens its own.
            var job = jobs.Start(_ =>
            {
                using var scope = scopes.CreateScope();
                var editor = scope.ServiceProvider.GetRequiredService<LibraryEditor>();

                return editor.RatePuzzleAsync(id).GetAwaiter().GetResult();
            });

            return Results.Accepted($"/api/analysis/{job.Id}", job);
        });

        // ---- rating the whole store ----------------------------------------------------------
        // Not a job with a result: this is measured in days. It reports progress and can be stopped,
        // and because every rating is written as it is made, starting again resumes rather than
        // repeats.

        admin.MapGet("/rating/run", (RatingRunner runner) => runner.Status);

        // `options=true` also counts how many ways forward each position offered. It roughly
        // doubles the time per puzzle, so it belongs to a run over a collection rather than to one
        // over the three-million-puzzle corpus, and it is off unless asked for.
        //
        // `workers=n` rates on fewer than every core, which is only worth asking for to leave the
        // machine usable for something else while a pass measured in days goes on.
        admin.MapPost("/rating/run", (
            RatingRunner runner, string? collection, string? level, bool? backtracking, bool? options,
            int? workers) =>
        {
            var maxLevel = level is { Length: > 0 } && Enum.TryParse<SolverStrategyLevel>(level, true, out var parsed)
                ? parsed
                : SolverStrategyLevel.Expert;

            return runner.Start(collection, maxLevel, backtracking ?? true, options ?? false, workers);
        });

        admin.MapDelete("/rating/run", (RatingRunner runner) => runner.Stop());

        // ---- making puzzles ---------------------------------------------------------------------
        // Not a job with a result either, and for the opposite reason to rating: a target difficulty
        // is reached by generating puzzles and discarding the ones that miss, so nothing bounds how
        // many attempts it takes. It reports progress, it stores what it finds as it finds it, and
        // it can be stopped — which is what makes a target nobody can reach survivable.

        admin.MapGet("/generation/run", (GenerationRunner runner) => runner.Status);

        admin.MapPost("/generation/run", (
            GenerationRequestDto request, GenerationRunner runner, CancellationToken token) =>
            runner.StartAsync(request, token));

        admin.MapDelete("/generation/run", (GenerationRunner runner) => runner.Stop());

        // ---- players ---------------------------------------------------------------------------
        // What somebody has achieved is a fact about the installation, so it is a row: clearing site
        // data should not lose a year of solves, and one person on a phone and a laptop is one
        // person. The same now goes for the games they are part-way through.
        //
        // Three kinds of rule, and each endpoint below says which it follows:
        //
        // - first-person: only the player in the url, signed in as themselves. Recording a solve,
        //   games in progress, restore points, and everything about friendships.
        // - the circle: the player themselves and their friends. Solves, and the leaderboard built
        //   from them — a stranger's evenings are not theirs to read.
        // - the roster: names, which the friend search shows to anybody signed in, because finding
        //   somebody is the point of it.
        //
        // Creating a player is on the admin surface, at /api/accounts, where an invitation belongs.

        // Everybody on a household machine, where the roster *is* the way in: a name is chosen off it
        // before anybody is anybody, and only a host started with Auth:PlayerBypass works that way.
        // Everywhere else it is the circle, because the row carries a count of solves.
        player.MapGet("/players", async (
            CurrentPlayer? current,
            AuthOptions auth,
            PlayerLibrary players,
            FriendLibrary friends,
            CancellationToken token) =>
        {
            if (auth.PlayerBypass)
                return Results.Ok(await players.GetPlayersAsync(cancellationToken: token));

            if (current is null)
                return Results.Ok(Array.Empty<PlayerDto>());

            return Results.Ok(await players.GetPlayersAsync(await friends.CircleOfAsync(current.Id, token), token));
        });

        admin.MapPost("/players", (
            PlayerRequestDto request, PlayerLibrary players, CancellationToken token) =>
            players.CreatePlayerAsync(request, token));

        player.MapGet("/players/{id}", async (
            string id,
            CurrentPlayer? current,
            AuthOptions auth,
            PlayerLibrary players,
            FriendLibrary friends,
            CancellationToken token) =>
        {
            if (!auth.PlayerBypass && await NotInYourCircle(current, id, friends, "see that player", token) is { } refusal)
                return refusal;

            var player = await players.FindPlayerAsync(id, token);
            return player is null ? Results.NotFound() : Results.Ok(player);
        });

        // What this player has solved, newest first — for themselves and their friends, and all of
        // it for either. `?collection=` narrows it, which is what lets the picker mark the rows of
        // one collection without reading a whole career.
        player.MapGet("/players/{id}/results", async (
            string id,
            string? collection,
            CurrentPlayer? current,
            PlayerLibrary players,
            FriendLibrary friends,
            CancellationToken token) =>
        {
            if (await NotInYourCircle(current, id, friends, "see those solves", token) is { } refusal)
                return refusal;

            return Results.Ok(await players.GetResultsAsync(id, collection, token));
        });

        // Everything the caller and their friends have solved, in one list, for the central
        // leaderboard. First-person: it is *your* circle that is read, so the route has to be you —
        // what anybody may see of anybody else is decided by the friendship, not by the url.
        player.MapGet("/players/{id}/circle/results", async (
            string id,
            CurrentPlayer? current,
            PlayerLibrary players,
            FriendLibrary friends,
            CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "see your circle's solves") is { } refusal)
                return refusal;

            var circle = await friends.CircleOfAsync(id, token);

            return Results.Ok(await players.GetCircleResultsAsync(circle, token));
        });

        // Records a finished puzzle. Never destructive: the first solve writes the row and a later
        // one is counted, and nothing ever rewrites the first — that is the run that is compared.
        //
        // The route id does not decide whose result this is; the session does, and a route that
        // disagrees is refused rather than quietly redirected. Until it was, anybody could record a
        // solve as anybody, which makes a leaderboard a suggestion.
        player.MapPost("/players/{id}/results", async (
            string id,
            RecordSolveRequestDto request,
            CurrentPlayer? current,
            PlayerLibrary players,
            CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "record a solve") is { } refusal)
                return refusal;

            return Results.Ok(await players.RecordSolveAsync(id, request, token));
        });

        // ---- scanned puzzles --------------------------------------------------------------------
        // Puzzles read off paper by the scan screen, kept in the user store so that they can be
        // played like any other. The server decides what is kept: the id is computed here, the
        // solutions counted and the puzzle rated here, and the client's verdict is a courtesy.

        // The circle's scans, yours and your friends', as one list. First-person, like the circle's
        // results: it is your circle that is read, and who that is is decided by the friendships.
        player.MapGet("/players/{id}/scans", async (
            string id, CurrentPlayer? current, ScanLibrary scans, FriendLibrary friends, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "see the puzzles your circle has scanned") is { } refusal)
                return refusal;

            return Results.Ok(await scans.GetScansAsync(id, await friends.CircleOfAsync(id, token), token));
        });

        // Keeps a scanned puzzle, credited to you if you are the first — or says which library puzzle
        // it already is. First-person like recording a solve; rate limited because it spends a solve.
        player.MapPost("/players/{id}/scans", async (
            string id, ScanRequestDto request, CurrentPlayer? current, ScanLibrary scans, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "keep a scanned puzzle") is { } refusal)
                return refusal;

            return Results.Ok(await scans.KeepAsync(id, request, token));
        })
        .RequireRateLimiting(ScanPolicy);

        // Names a scan in your own list. PATCH, like naming a puzzle in the library: a label, not the
        // thing. The name is yours; a friend who scanned the same page keeps theirs.
        player.MapPatch("/players/{id}/scans/{puzzleId}", async (
            string id, string puzzleId, ScanLabelRequestDto request, CurrentPlayer? current, ScanLibrary scans,
            CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "name a scanned puzzle") is { } refusal)
                return refusal;

            await scans.SetLabelAsync(id, puzzleId, request, token);

            return Results.NoContent();
        });

        // Takes a puzzle out of your own scanned list, with your game in progress on it; the puzzle
        // itself goes once nobody else lists it or is playing it. Your solves of it stay.
        player.MapDelete("/players/{id}/scans/{puzzleId}", async (
            string id, string puzzleId, CurrentPlayer? current, ScanLibrary scans, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "delete a scanned puzzle") is { } refusal)
                return refusal;

            await scans.DeleteAsync(id, puzzleId, token);

            return Results.NoContent();
        });

        // ---- games in progress ------------------------------------------------------------------
        // The board, the notes, the undo stack, the clock and the help so far, written on every
        // change so that a game follows its player between devices. First-person both ways: a
        // half-finished grid is nobody else's business, friendship included.

        player.MapGet("/players/{id}/games", async (
            string id, CurrentPlayer? current, PlayerLibrary players, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "see games in progress") is { } refusal)
                return refusal;

            return Results.Ok(await players.GetGamesAsync(id, token));
        });

        // 204 when there is none, the usual answer to a question asked every time a puzzle is opened.
        player.MapGet("/players/{id}/games/{puzzleId}", async (
            string id, string puzzleId, CurrentPlayer? current, PlayerLibrary players, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "open a game in progress") is { } refusal)
                return refusal;

            var game = await players.GetGameAsync(id, puzzleId, token);

            return game is null ? Results.NoContent() : Results.Ok(game);
        });

        // A PUT because there is one per puzzle and saving again replaces it.
        player.MapPut("/players/{id}/games/{puzzleId}", async (
            string id,
            string puzzleId,
            SaveGameRequestDto request,
            CurrentPlayer? current,
            PlayerLibrary players,
            CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "save a game in progress") is { } refusal)
                return refusal;

            await players.SaveGameAsync(id, puzzleId, request, token);

            return Results.NoContent();
        });

        player.MapDelete("/players/{id}/games/{puzzleId}", async (
            string id, string puzzleId, CurrentPlayer? current, PlayerLibrary players, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "throw a game away") is { } refusal)
                return refusal;

            await players.DeleteGameAsync(id, puzzleId, token);

            return Results.NoContent();
        });

        // A board a player put aside on one puzzle, to go back to later. First-person both ways,
        // like a game in progress: a half-finished grid is nobody else's business.
        //
        // 204 when there is none, because that is the usual answer to a question asked every time
        // a puzzle is opened, and a 404 would put a failure in the console that is not one.
        player.MapGet("/players/{id}/restore-points/{puzzleId}", async (
            string id,
            string puzzleId,
            CurrentPlayer? current,
            PlayerLibrary players,
            CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "read a restore point") is { } refusal)
                return refusal;

            var point = await players.GetRestorePointAsync(id, puzzleId, token);

            return point is null ? Results.NoContent() : Results.Ok(point);
        });

        // A PUT because there is one per puzzle and saving again replaces it.
        player.MapPut("/players/{id}/restore-points/{puzzleId}", async (
            string id,
            string puzzleId,
            SaveRestorePointRequestDto request,
            CurrentPlayer? current,
            PlayerLibrary players,
            CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "keep a restore point") is { } refusal)
                return refusal;

            return Results.Ok(await players.SaveRestorePointAsync(id, puzzleId, request, token));
        });

        // ---- friends ----------------------------------------------------------------------------
        // Who may see whose solves. All first-person: what a player can change is their own side of
        // a friendship, and what they can read is who they are connected to.

        player.MapGet("/players/{id}/friends", async (
            string id, CurrentPlayer? current, FriendLibrary friends, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "see who your friends are") is { } refusal)
                return refusal;

            return Results.Ok(await friends.GetFriendsAsync(id, token));
        });

        // Part of a name, or a whole address. The literal segment wins over {otherId}, which is
        // only mapped for PUT and DELETE anyway.
        player.MapGet("/players/{id}/friends/search", async (
            string id, string? q, CurrentPlayer? current, FriendLibrary friends, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "look for friends") is { } refusal)
                return refusal;

            return Results.Ok(await friends.SearchAsync(id, q, token));
        });

        // "I want to be friends with them": a request, or — when they have already asked — the yes
        // to theirs. A PUT because asking twice is asking once.
        player.MapPut("/players/{id}/friends/{otherId}", async (
            string id, string otherId, CurrentPlayer? current, FriendLibrary friends, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "ask somebody to be friends") is { } refusal)
                return refusal;

            return Results.Ok(await friends.RequestAsync(id, otherId, token));
        });

        // "I do not": refuses a request, withdraws one, or ends a friendship. 204 whichever it was,
        // and when there was nothing to undo.
        player.MapDelete("/players/{id}/friends/{otherId}", async (
            string id, string otherId, CurrentPlayer? current, FriendLibrary friends, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "change who your friends are") is { } refusal)
                return refusal;

            await friends.RemoveAsync(id, otherId, token);

            return Results.NoContent();
        });

        // ---- playing together ----------------------------------------------------------------
        // A multi-grid puzzle split between two friends, half of the grids each, on one board both
        // are writing to at once. First-person like everything else here: the route says who is
        // asking, the session has to agree, and a game is only ever shown to the two people in it —
        // to anybody else it does not exist, which is a 404 rather than a 403.

        player.MapGet("/players/{id}/coop", async (
            string id, CurrentPlayer? current, CoopLibrary coop, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "see your games together") is { } refusal)
                return refusal;

            return Results.Ok(await coop.GetGamesAsync(id, token));
        });

        // Asks a friend, and makes the game. The one asking can start straight away on their own
        // half; the clock runs while either of them has it open.
        player.MapPost("/players/{id}/coop", async (
            string id, CoopInviteRequestDto request, CurrentPlayer? current, CoopLibrary coop,
            CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "ask somebody to play together") is { } refusal)
                return refusal;

            return Results.Ok(await coop.InviteAsync(id, request, token));
        });

        player.MapGet("/players/{id}/coop/{gameId}", async (
            string id, string gameId, CurrentPlayer? current, CoopLibrary coop, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "open a game together") is { } refusal)
                return refusal;

            return Results.Ok(await coop.GetGameAsync(gameId, id, token));
        });

        // Joining: saying yes to being asked, or coming back to a game you left. A PUT because
        // joining twice is joining once.
        player.MapPut("/players/{id}/coop/{gameId}", async (
            string id, string gameId, CurrentPlayer? current, CoopLibrary coop, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "join a game together") is { } refusal)
                return refusal;

            return Results.Ok(await coop.JoinAsync(gameId, id, token));
        });

        // Declining, withdrawing, or leaving part-way — all the same: you are out of it, the other
        // player carries on, and you can come back while they do. The game ends only when the
        // second of the two leaves.
        player.MapDelete("/players/{id}/coop/{gameId}", async (
            string id, string gameId, CurrentPlayer? current, CoopLibrary coop, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "leave a game together") is { } refusal)
                return refusal;

            await coop.LeaveAsync(gameId, id, token);

            return Results.NoContent();
        });

        // Each of these answers with the event it caused, which the stream also carries: a client
        // whose stream is a moment behind does not have to wait for it to hear how its own move went.
        player.MapPost("/players/{id}/coop/{gameId}/moves", async (
            string id, string gameId, CoopMoveRequestDto request, CurrentPlayer? current,
            CoopLibrary coop, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "move in a game together") is { } refusal)
                return refusal;

            return Results.Ok(await coop.MoveAsync(gameId, id, request, token));
        });

        player.MapPost("/players/{id}/coop/{gameId}/undo", async (
            string id, string gameId, CurrentPlayer? current, CoopLibrary coop, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "undo in a game together") is { } refusal)
                return refusal;

            return Results.Ok(await coop.UndoAsync(gameId, id, token));
        });

        player.MapPost("/players/{id}/coop/{gameId}/help", async (
            string id, string gameId, CoopHelpRequestDto request, CurrentPlayer? current,
            CoopLibrary coop, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "count help in a game together") is { } refusal)
                return refusal;

            return Results.Ok(await coop.HelpAsync(gameId, id, request, token));
        });

        // The other player's moves as they happen: server-sent events, one JSON event per message.
        // The whole game first, then every change after it in order. Being connected is what counts
        // as having the board in front of you, and so what keeps the shared clock running.
        player.MapGet("/players/{id}/coop/{gameId}/events", async (
            string id, string gameId, CurrentPlayer? current, CoopLibrary coop, HttpContext context,
            IHostApplicationLifetime lifetime, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "follow a game together") is { } refusal)
                return refusal;

            // Before anything is written, so that a game that is not theirs is an ordinary 404.
            var watcher = await coop.WatchAsync(gameId, id, token);

            try
            {
                // Stopping the host ends the stream too. Without it a shutdown waits for every open
                // board to be closed by hand, which in practice is the stop script's timeout.
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.ApplicationStopping);

                await StreamAsync(context, watcher.Events, stop.Token);
            }
            finally
            {
                await coop.UnwatchAsync(gameId, watcher);
            }

            return Results.Empty;
        });

        // ---- duels ---------------------------------------------------------------------------
        // Two friends racing on one puzzle, each on their own board, each seeing how far the other
        // has got. First-person, like a game together: a duel is shown only to the two in it.

        player.MapGet("/players/{id}/duels", async (
            string id, CurrentPlayer? current, DuelLibrary duels, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "see your duels") is { } refusal)
                return refusal;

            return Results.Ok(await duels.GetDuelsAsync(id, token));
        });

        // Challenges a friend. Refused with a 409 when either of the two has already solved or
        // started the puzzle: that race would be over before it began.
        player.MapPost("/players/{id}/duels", async (
            string id, DuelChallengeRequestDto request, CurrentPlayer? current, DuelLibrary duels,
            CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "challenge somebody") is { } refusal)
                return refusal;

            return Results.Ok(await duels.ChallengeAsync(id, request, token));
        });

        player.MapGet("/players/{id}/duels/{duelId}", async (
            string id, string duelId, CurrentPlayer? current, DuelLibrary duels, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "open a duel") is { } refusal)
                return refusal;

            return Results.Ok(await duels.GetDuelAsync(duelId, id, token));
        });

        // Accepting: the count starts. A PUT because accepting twice is accepting once.
        player.MapPut("/players/{id}/duels/{duelId}", async (
            string id, string duelId, CurrentPlayer? current, DuelLibrary duels, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "accept a duel") is { } refusal)
                return refusal;

            return Results.Ok(await duels.AcceptAsync(duelId, id, token));
        });

        // Declining, withdrawing, or — once it has begun — forfeiting.
        player.MapDelete("/players/{id}/duels/{duelId}", async (
            string id, string duelId, CurrentPlayer? current, DuelLibrary duels, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "leave a duel") is { } refusal)
                return refusal;

            return Results.Ok(await duels.LeaveAsync(duelId, id, token));
        });

        // The player's own board as it stands. Answers with the duel, which says whether it won.
        player.MapPost("/players/{id}/duels/{duelId}/board", async (
            string id, string duelId, DuelBoardRequestDto request, CurrentPlayer? current,
            DuelLibrary duels, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "race in a duel") is { } refusal)
                return refusal;

            return Results.Ok(await duels.ReportAsync(duelId, id, request, token));
        });

        // The duel as it changes: server-sent events, each one the whole duel.
        player.MapGet("/players/{id}/duels/{duelId}/events", async (
            string id, string duelId, CurrentPlayer? current, DuelLibrary duels, HttpContext context,
            IHostApplicationLifetime lifetime, CancellationToken token) =>
        {
            if (NotYourOwn(current, id, "follow a duel") is { } refusal)
                return refusal;

            var watcher = await duels.WatchAsync(duelId, id, token);

            try
            {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.ApplicationStopping);

                await StreamAsync(context, watcher.Events, stop.Token);
            }
            finally
            {
                duels.Unwatch(duelId, watcher);
            }

            return Results.Empty;
        });

        // How one puzzle has gone for the reader and their friends, quickest first solve first. The
        // multiplayer question, and it needs no schema of its own — a result is keyed by player and
        // puzzle, so a race is a query. Nobody at all has no circle, and is refused rather than
        // shown an empty board that would read as "nobody has done this".
        player.MapGet("/puzzles/{id}/leaderboard", async (
            string id,
            CurrentPlayer? current,
            PlayerLibrary players,
            FriendLibrary friends,
            CancellationToken token) =>
        {
            if (current is null)
                return Results.Problem(
                    "Only a signed-in player has friends to compare with.",
                    statusCode: StatusCodes.Status403Forbidden, title: "Not allowed");

            var circle = await friends.CircleOfAsync(current.Id, token);

            return Results.Ok(await players.GetLeaderboardAsync(id, circle, token));
        });

        // ---- reference ----------------------------------------------------------------------

        player.MapGet("/strategies", (PuzzleService puzzles) => puzzles.GetStrategies());

        // ---- techniques ---------------------------------------------------------------------
        // the same catalogue as /strategies, but with the prose and the worked examples the
        // explanation pages are built from

        player.MapGet("/techniques", (TechniqueLibrary techniques) => techniques.GetTechniques());

        player.MapGet("/techniques/{slug}", (string slug, TechniqueLibrary techniques) =>
            techniques.GetTechnique(slug));

        // Practice boards: positions where a technique applies, served without the answer. A move
        // is judged here rather than in the browser so the pattern only travels once the player
        // has found it, asked for a hint, or given up. All three are lookups in a file that was
        // mined offline — nothing is solved — so none of them is rate limited like a hint.
        player.MapGet("/techniques/{slug}/practice", (string slug, TechniqueLibrary techniques) =>
            techniques.GetPractice(slug));

        player.MapPost("/techniques/{slug}/practice/{id}/check",
            (string slug, string id, PracticeMoveDto move, TechniqueLibrary techniques) =>
                techniques.Check(slug, id, move));

        player.MapGet("/techniques/{slug}/practice/{id}/hint",
            (string slug, string id, TechniqueLibrary techniques) => techniques.Hint(slug, id));

        player.MapGet("/techniques/{slug}/practice/{id}/answer",
            (string slug, string id, TechniqueLibrary techniques) => techniques.Answer(slug, id));
    }

    /// <summary>
    /// How long a stream may go quiet before a comment is sent down it. Cloudflare closes a proxied
    /// connection that has said nothing for a hundred seconds, and two people thinking about the
    /// same block can easily say nothing for longer than that.
    /// </summary>
    private static readonly TimeSpan StreamKeepAlive = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Writes a watcher's events to the response as server-sent events until the watcher is closed —
    /// the game is over, or the watcher fell too far behind — or the caller goes away. Shared by the
    /// games together and the duels.
    /// <para>
    /// Flushed after every batch and unbuffered from the start, because the whole point is that the
    /// other player sees a move as it is made: a proxy holding the bytes back until it had a page of
    /// them would be a game played by post.
    /// </para>
    /// </summary>
    private static async Task StreamAsync<T>(HttpContext context, ChannelReader<T> events, CancellationToken token)
    {
        var response = context.Response;
        var json = context.RequestServices
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>()
            .Value.SerializerOptions;

        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache, no-transform";
        response.Headers["X-Accel-Buffering"] = "no";
        context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();

        try
        {
            // something at once, so the response has started and nothing in between has a reason to
            // sit on it waiting for more
            await response.WriteAsync(": connected\n\n", token);
            await response.Body.FlushAsync(token);

            while (true)
            {
                bool more;

                using (var quiet = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    quiet.CancelAfter(StreamKeepAlive);

                    try
                    {
                        more = await events.WaitToReadAsync(quiet.Token);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        await response.WriteAsync(": still here\n\n", token);
                        await response.Body.FlushAsync(token);
                        continue;
                    }
                }

                if (!more)
                    break;

                while (events.TryRead(out var change))
                    await response.WriteAsync($"data: {JsonSerializer.Serialize(change, json)}\n\n", token);

                await response.Body.FlushAsync(token);
            }
        }
        catch (OperationCanceledException)
        {
            // the player closed the board, lost the connection, or the host is stopping
        }
        catch (IOException)
        {
            // the same, noticed by the socket rather than by the token
        }
    }

    /// <summary>
    /// A comma-separated query parameter as the values in it, with the empties dropped.
    /// <para>
    /// One parameter rather than the repeated <c>?exclude=a&amp;exclude=b</c> form, which model
    /// binding would also take: these are ids a client is subtracting from a draw, they arrive in
    /// their dozens, and a url that repeats the key for each of them is longer and no clearer.
    /// </para>
    /// </summary>
    private static string[] Split(string? values) =>
        string.IsNullOrWhiteSpace(values)
            ? []
            : values.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// The refusal for a first-person endpoint reached by somebody other than the player in its
    /// url, or null when it is theirs.
    /// <para>
    /// The route id does not decide whose row is touched; the session does, and a route that
    /// disagrees is refused rather than quietly redirected. The id stays in the url because it is
    /// the resource being addressed, and a client that means somebody else has a bug worth hearing
    /// about. Nobody at all — a service token, or the household machine with no name chosen — is
    /// refused the same way, since there is nobody for it to be theirs.
    /// </para>
    /// </summary>
    /// <param name="doing">What was being attempted, to finish "Only a signed-in player can …".</param>
    private static IResult? NotYourOwn(CurrentPlayer? current, string id, string doing)
    {
        if (current is null)
            return Results.Problem(
                $"Only a signed-in player can {doing}.",
                statusCode: StatusCodes.Status403Forbidden, title: "Not allowed");

        if (!string.Equals(current.Id, id, StringComparison.Ordinal))
            return Results.Problem(
                $"Signed in as '{current.Id}', so you cannot {doing} as '{id}'.",
                statusCode: StatusCodes.Status403Forbidden, title: "Not allowed");

        return null;
    }

    /// <summary>
    /// The refusal for an endpoint about a player whose solves the caller may not see, or null when
    /// they may: it is them, or a friend of theirs.
    /// <para>
    /// 403 rather than 404 for somebody who is there and not a friend. The friend search already
    /// says who plays here, so pretending not to know them would hide nothing — and "you are not
    /// friends" is the one answer that tells the reader what to do about it.
    /// </para>
    /// </summary>
    /// <param name="doing">What was being attempted, to finish "… cannot …".</param>
    private static async Task<IResult?> NotInYourCircle(
        CurrentPlayer? current, string id, FriendLibrary friends, string doing, CancellationToken token)
    {
        if (current is null)
            return Results.Problem(
                $"Only a signed-in player can {doing}.",
                statusCode: StatusCodes.Status403Forbidden, title: "Not allowed");

        if (!await friends.CanSeeAsync(current.Id, id, token))
            return Results.Problem(
                $"'{id}' is not a friend of yours, so you cannot {doing}.",
                statusCode: StatusCodes.Status403Forbidden, title: "Not allowed");

        return null;
    }
}
