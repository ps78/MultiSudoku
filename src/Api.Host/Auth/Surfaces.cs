using SudokuLib.Api.Services;

namespace SudokuLib.Api.Host.Auth;

/// <summary>
/// The three halves the API has, which are three because two of them are not one.
/// <para>
/// The player surface has to be frictionless for people who are not the author. The admin surface
/// has one user, needs no friendliness at all, and is where a mistake costs the corpus. Protecting
/// them the same way is the mistake this enum exists to make impossible to write down.
/// </para>
/// </summary>
public enum Surface
{
    /// <summary>Answers anybody. Health, and the two endpoints signing in has to reach first.</summary>
    Public,

    /// <summary>A session, an Access assertion, or — on a development machine only — a header.</summary>
    Player,

    /// <summary>A verified Access assertion that resolves to an enabled administrator here.</summary>
    Admin
}

/// <summary>Which surface an endpoint was mapped onto.</summary>
/// <remarks>
/// Metadata rather than a filter on the group, for two reasons. It can be asserted about — a test
/// walks every route the host maps and fails when one carries none — and, more usefully, the gate
/// itself reads it: an endpoint under <c>/api</c> with no marker is refused at runtime rather than
/// served. Forgetting to choose a group is then a 500 on the first request instead of an open door.
/// </remarks>
public sealed record SurfaceMarker(Surface Surface);

/// <summary>
/// Builds the three groups and the gate in front of them, and is the only place any of them is made.
/// <para>
/// Protection is a property of the group rather than something each endpoint remembers to ask for,
/// so a new endpoint is protected by which group it was added to.
/// </para>
/// <para>
/// The gate is middleware rather than an endpoint filter, and that is not a style choice. A filter
/// runs <i>after</i> the framework has bound the handler's arguments, so a filter that works out who
/// is asking cannot be what a handler's <see cref="CurrentPlayer"/> parameter is bound from — it
/// would always be null. Middleware placed after routing runs before binding, before the body is
/// read, and before the endpoint exists as anything but a route match.
/// </para>
/// </summary>
public static class Surfaces
{
    #region Public properties and methods

    /// <summary>Endpoints anybody may call. There are three, and adding a fourth is a decision.</summary>
    public static RouteGroupBuilder MapPublic(this WebApplication app) =>
        app.MapGroup("/api").WithMetadata(new SurfaceMarker(Surface.Public));

    /// <summary>Endpoints an invited player may call.</summary>
    public static RouteGroupBuilder MapPlayer(this WebApplication app) =>
        app.MapGroup("/api").WithMetadata(new SurfaceMarker(Surface.Player));

    /// <summary>Endpoints that write the corpus, spend the Pi, or decide who may play.</summary>
    public static RouteGroupBuilder MapAdmin(this WebApplication app) =>
        app.MapGroup("/api").WithMetadata(new SurfaceMarker(Surface.Admin));

    /// <summary>
    /// Decides every request against the surface its endpoint declares. Goes after
    /// <c>UseRouting</c>, so that there is an endpoint to ask about, and after <c>UseCors</c>, so
    /// that a preflight is answered rather than refused.
    /// </summary>
    public static WebApplication UseSurfaces(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var endpoint = context.GetEndpoint();

            // Nothing matched: let the pipeline produce its own 404 rather than inventing one here.
            if (endpoint is null)
            {
                await next(context);
                return;
            }

            // The router's own answer to "that path exists, but not for this method", which is a
            // bare Endpoint rather than a RouteEndpoint because nothing here mapped it. It carries
            // no metadata, so without this it reads exactly like an endpoint somebody forgot to put
            // on a surface — and every 405 under /api came back as a 500 saying the server was
            // misconfigured, with an error in the log to match. Serving it discloses nothing the
            // 404 beside it does not: both say whether a path exists, and neither runs any handler.
            if (endpoint is not RouteEndpoint)
            {
                await next(context);
                return;
            }

            var marker = endpoint.Metadata.GetMetadata<SurfaceMarker>();

            if (marker is null)
            {
                // Everything outside /api is the two front ends and their assets, which are files
                // and are nobody's secret; the API behind them is what this gate is for.
                if (!context.Request.Path.StartsWithSegments("/api"))
                {
                    await next(context);
                    return;
                }

                // Mapped onto the app instead of onto a group. Refusing rather than serving is the
                // point: the failure mode of forgetting has to be an outage and not an open door.
                app.Logger.LogError("The endpoint {Endpoint} is under /api and declares no surface, " +
                                    "so it has been refused. Map it onto MapPublic, MapPlayer or " +
                                    "MapAdmin.", endpoint.DisplayName);

                await Refused(context, StatusCodes.Status500InternalServerError,
                    "This endpoint is misconfigured and has been refused.");

                return;
            }

            var refusal = marker.Surface switch
            {
                Surface.Public => null,
                Surface.Player => await PlayerGate(context),
                _ => await AdminGate(context)
            };

            if (refusal is null)
                await next(context);
            else
                await refusal.ExecuteAsync(context);
        });

        return app;
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// A session, an assertion, or the development header — in that order, and 401 when none of
    /// them. Null means let it through.
    /// <para>
    /// The assertion path is not a nicety: the builder is served from behind Access and has no
    /// session, but it reads puzzles and shapes like any other client, and those are player
    /// endpoints. An administrator is a player too.
    /// </para>
    /// </summary>
    private static async Task<IResult?> PlayerGate(HttpContext context)
    {
        var services = context.RequestServices;
        var options = services.GetRequiredService<AuthOptions>();

        // The cheap string read first, so that the usual request costs one indexed lookup and the
        // unusual one is not paid for on every call.
        if (SessionCookie.Read(context.Request) is { Length: > 0 } token)
        {
            var session = await services.GetRequiredService<AuthService>()
                .ResolveAsync(token, context.RequestAborted);

            if (session is not null)
            {
                CurrentPlayer.Set(context, new CurrentPlayer(
                    session.PlayerId, session.Player?.IsAdmin ?? false, session.Id));

                return null;
            }

            // A token that was presented and is not usable is an answer, not a reason to go
            // looking for another way in: signing out and then being let through as somebody
            // else would be a surprising thing for a shared browser to do.
            //
            // Except on the household machine, which has no sign-in screen to send anybody to, so
            // a 401 there is a dead end rather than an answer. That is no hypothetical: the cookie
            // has no Domain, so signing in through run_player.ps1 leaves the Pi's session on
            // localhost:5174, and run_player_local.ps1 then presents it to a host that never issued
            // it — refusing it took the roster and every collection with it. Ignored instead, the
            // request goes on to the header, which is the way in there anyway.
            if (!options.PlayerBypass)
                return Refusal(StatusCodes.Status401Unauthorized, "That session has expired. Sign in again.");
        }

        if (await AssertionAsync(context, options) is { } assertion)
        {
            if (await AdministratorAsync(context, assertion) is { } administrator)
            {
                CurrentPlayer.Set(context, administrator);
                return null;
            }

            // A service token is nobody here, and most of the player group does not need anybody —
            // reading the catalogue, listing puzzles. It gets through without an identity, and the
            // endpoints that do need one refuse it on their own terms.
            if (Accepted(options, assertion))
                return null;
        }

        // The household machine, where the player surface is simply open and a header says which of
        // the family is sitting there. Through even without one, because the first thing the player
        // app does is ask who plays here so that somebody can be chosen — a roster that needs an
        // identity to read is a roster nobody can get to. Being nobody is enough to read and not
        // enough to record a solve, which is the same rule as everywhere else.
        if (options.PlayerBypass)
        {
            if (context.Request.Headers["X-Player"].ToString() is not { Length: > 0 } chosen)
                return null;

            var player = await services.GetRequiredService<PlayerLibrary>()
                .FindPlayerAsync(chosen, context.RequestAborted);

            if (player is null)
                return Refusal(StatusCodes.Status401Unauthorized, $"There is no player '{chosen}'.");

            CurrentPlayer.Set(context, new CurrentPlayer(player.Id, false));

            return null;
        }

        return Refusal(StatusCodes.Status401Unauthorized, "Sign in to use this.");
    }

    /// <summary>
    /// A verified assertion that resolves to an enabled administrator, or a service token this
    /// installation has been told about. Nothing else, ever — there is no session path here.
    /// <para>
    /// That is the belt and braces the plan asked for, and it costs the builder nothing, because the
    /// builder is served from behind Access. A stolen session token is a year of somebody's solves;
    /// it is not the corpus.
    /// </para>
    /// </summary>
    private static async Task<IResult?> AdminGate(HttpContext context)
    {
        var options = context.RequestServices.GetRequiredService<AuthOptions>();

        // Refused at startup outside development, so reaching this line in the deployment is not
        // possible. See AuthOptions.Validate for why the condition is the environment and not the
        // binding.
        if (options.AdminBypass)
            return null;

        if (await AssertionAsync(context, options) is { } assertion)
        {
            if (await AdministratorAsync(context, assertion) is { } administrator)
            {
                CurrentPlayer.Set(context, administrator);
                return null;
            }

            if (Accepted(options, assertion))
                return null;
        }

        if (!options.AccessConfigured)
            return Refusal(StatusCodes.Status503ServiceUnavailable,
                "This installation has no Cloudflare Access configured, so nothing can prove it is " +
                "an administrator. Administer it with the multisudoku command line on the host.");

        return Refusal(AccessVerifier.ReadAssertion(context.Request) is null
                ? StatusCodes.Status401Unauthorized
                : StatusCodes.Status403Forbidden,
            "This needs an administrator.");
    }

    /// <summary>
    /// What Cloudflare says about this request, verified. Null when there is no Access in front of
    /// this installation, when the request carries no assertion, or when the one it carries does
    /// not check out.
    /// </summary>
    private static Task<AccessIdentity?> AssertionAsync(HttpContext context, AuthOptions options) =>
        options.AccessConfigured
            ? context.RequestServices.GetRequiredService<AccessVerifier>()
                .VerifyAsync(context.Request, context.RequestAborted)
            : Task.FromResult<AccessIdentity?>(null);

    /// <summary>
    /// The player row a verified assertion belongs to, when it belongs to an enabled administrator,
    /// and null in every other case.
    /// </summary>
    private static async Task<CurrentPlayer?> AdministratorAsync(HttpContext context, AccessIdentity identity)
    {
        if (identity.Email is not { Length: > 0 } email)
            return null;

        var player = await context.RequestServices.GetRequiredService<AuthService>()
            .FindAdministratorAsync(email, context.RequestAborted);

        return player is null ? null : new CurrentPlayer(player.Id, true);
    }

    /// <summary>
    /// Whether a verified assertion is a service token this installation has been told about.
    /// <para>
    /// Configuration rather than a row, because a service token has no address to look one up by:
    /// Cloudflare puts the client id in <c>common_name</c> and there is nobody behind it.
    /// </para>
    /// </summary>
    private static bool Accepted(AuthOptions options, AccessIdentity identity) =>
        identity.ServiceToken is { Length: > 0 } token &&
        options.ServiceTokens.Contains(token, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The same shape the exception handler writes, so a client has one thing to parse whether it
    /// was refused by the gate or by the work behind it.
    /// </summary>
    private static IResult Refusal(int status, string detail) =>
        Results.Problem(detail, statusCode: status, title: status switch
        {
            StatusCodes.Status401Unauthorized => "Not signed in",
            StatusCodes.Status403Forbidden => "Not allowed",
            StatusCodes.Status500InternalServerError => "Misconfigured",
            _ => "Unavailable"
        });

    private static Task Refused(HttpContext context, int status, string detail) =>
        Refusal(status, detail).ExecuteAsync(context);

    #endregion
}
