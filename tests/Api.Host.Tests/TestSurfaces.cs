using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// What a stranger gets back.
/// <para>
/// Two kinds of test, and both are needed. The first kind reads the routing table and asserts about
/// its shape: that every endpoint belongs to a surface, that only three answer anybody, that nothing
/// which writes is on the player surface unless somebody wrote down why. Those catch the mistake
/// that actually happens — a new endpoint mapped onto the nearest group to hand — at the moment it
/// is made rather than after it is deployed. The second kind makes real requests and looks at the
/// status code, because a marker is only a claim until a filter enforces it.
/// </para>
/// </summary>
public class TestSurfaces
{
    #region Fields

    /// <summary>
    /// Endpoints that change something on the wire but not in the store, plus the two that signing
    /// in cannot do without. Everything else that is not a GET has to be on the admin surface, and
    /// <see cref="TestEveryWriteIsAdminUnlessItIsNamedHere"/> is what says so.
    /// <para>
    /// A line here is a decision somebody made on purpose. Adding one to make a test pass is the
    /// thing this list exists to make impossible to do quietly.
    /// </para>
    /// </summary>
    private static readonly Dictionary<string, string> _writesThatAreNotAdmin = new()
    {
        ["POST /api/auth/request"] = "asks for a code; nobody has a session to ask with yet",
        ["POST /api/auth/verify"] = "offers the code back; this is what issues the session",
        ["POST /api/auth/logout"] = "ends your own session and nothing else",
        ["DELETE /api/auth/sessions/{id:int}"] = "signs one of your own devices out",
        ["POST /api/puzzles"] = "describes a board; a POST because a 5-cross is 369 characters",
        ["POST /api/puzzles/solve"] = "brute-force solve of a board in the body; stores nothing",
        ["POST /api/puzzles/hint"] = "one step of a solve of a board in the body; stores nothing",
        ["POST /api/techniques/{slug}/practice/{id}/check"] = "judges one move on a practice " +
                                                               "board; stores nothing",
        ["POST /api/players/{id}/results"] = "records your own solve, and only your own",
        ["POST /api/players/{id}/scans"] = "keeps a puzzle you scanned, credited to you; the server " +
                                           "counts its solutions and rates it, and refuses one that " +
                                           "is not proper",
        ["PATCH /api/players/{id}/scans/{puzzleId}"] = "names a puzzle in your own scanned list",
        ["DELETE /api/players/{id}/scans/{puzzleId}"] = "takes a puzzle out of your own scanned list, " +
                                                        "and the puzzle only once nobody else has it",
        ["PUT /api/players/{id}/restore-points/{puzzleId}"] = "keeps one board of your own per " +
                                                              "puzzle, and only your own",
        ["PUT /api/players/{id}/games/{puzzleId}"] = "writes down your own game in progress, and " +
                                                     "only your own",
        ["DELETE /api/players/{id}/games/{puzzleId}"] = "throws away your own game in progress",
        ["PUT /api/players/{id}/friends/{otherId}"] = "asks somebody to be your friend, or says yes " +
                                                      "to their asking; your side only",
        ["DELETE /api/players/{id}/friends/{otherId}"] = "says no, withdraws, or ends a friendship; " +
                                                         "your side only",
        ["POST /api/players/{id}/coop"] = "asks one of your own friends to play a board together",
        ["PUT /api/players/{id}/coop/{gameId}"] = "says yes to being asked, or comes back to a game " +
                                                  "you left; yours only",
        ["DELETE /api/players/{id}/coop/{gameId}"] = "takes you out of a game you are in; it ends " +
                                                     "only once both of you have left",
        ["POST /api/players/{id}/coop/{gameId}/moves"] = "writes in your own half of a board you share; " +
                                                         "the other half is refused",
        ["POST /api/players/{id}/coop/{gameId}/undo"] = "takes back your own last move on a shared " +
                                                        "board, never the other player's",
        ["POST /api/players/{id}/coop/{gameId}/help"] = "counts a hint or a check you had on a " +
                                                        "shared board",
        ["POST /api/players/{id}/duels"] = "challenges one of your own friends to race on a puzzle " +
                                           "neither of you has touched",
        ["PUT /api/players/{id}/duels/{duelId}"] = "accepts a duel you were challenged to; yours only",
        ["DELETE /api/players/{id}/duels/{duelId}"] = "declines, withdraws or forfeits a duel you are in",
        ["POST /api/players/{id}/duels/{duelId}/board"] = "reports your own board in a duel; only how " +
                                                          "full it is reaches the other player"
    };

    #endregion
    #region The shape of the routing table

    [Fact]
    public void TestEveryEndpointDeclaresASurface()
    {
        using var host = new TestHost();

        var endpoints = Api(host);

        // Not a formality: a test that found nothing would pass, and this one is the whole argument
        // that an unprotected endpoint cannot be added without noticing.
        endpoints.Should().HaveCountGreaterThan(40);

        endpoints
            .Where(endpoint => endpoint.Surface is null)
            .Select(endpoint => endpoint.Route)
            .Should().BeEmpty("every endpoint under /api must be mapped onto a surface, and the " +
                              "only way to map one without is to map it straight onto the app");
    }

    [Fact]
    public void TestOnlyThreeEndpointsAnswerAnybody()
    {
        using var host = new TestHost();

        Api(host)
            .Where(endpoint => endpoint.Surface == Surface.Public)
            .Select(endpoint => endpoint.Route)
            .Should().BeEquivalentTo([
                "GET /api/health",
                "POST /api/auth/request",
                "POST /api/auth/verify"
            ]);
    }

    [Fact]
    public void TestEveryWriteIsAdminUnlessItIsNamedHere()
    {
        using var host = new TestHost();

        Api(host)
            .Where(endpoint => endpoint.Method != "GET")
            .Where(endpoint => endpoint.Surface != Surface.Admin)
            .Select(endpoint => endpoint.Route)
            .Should().OnlyContain(route => _writesThatAreNotAdmin.ContainsKey(route));
    }

    [Fact]
    public void TestNothingNamedAsAnAllowedWriteHasGoneAway()
    {
        using var host = new TestHost();

        var routes = Api(host).Select(endpoint => endpoint.Route).ToHashSet();

        // The other half of the list above. Without this, deleting an endpoint would leave a line
        // behind that quietly permits a future one of the same name.
        _writesThatAreNotAdmin.Keys
            .Where(route => !routes.Contains(route))
            .Should().BeEmpty();
    }

    /// <summary>
    /// The endpoints that cost something carry a limit. Two kinds of cost: mail, which is money and
    /// is reachable by anybody, and a human solve of a 5-cross, which is seconds of a Pi shared with
    /// two other services and is reachable by any player.
    /// </summary>
    [Fact]
    public void TestWhatCostsSomethingIsRateLimited()
    {
        using var host = new TestHost();

        var limited = Api(host)
            .Where(endpoint => endpoint.Limit is not null)
            .Select(endpoint => endpoint.Route);

        limited.Should().BeEquivalentTo([
            "POST /api/auth/request",
            "POST /api/auth/verify",
            "POST /api/puzzles",
            "POST /api/puzzles/solve",
            "POST /api/puzzles/hint",
            "POST /api/players/{id}/scans"
        ]);
    }

    #endregion
    #region What a stranger gets back

    [Fact]
    public async Task TestHealthAnswersAnybody()
    {
        using var host = new TestHost();

        var response = await host.CreateClient().GetAsync("/api/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// The app cannot render anything until it knows which of the two ways in this installation has,
    /// and it has to be able to ask without being anybody. A published host always answers the same
    /// thing; only a development machine says otherwise.
    /// </summary>
    [Fact]
    public async Task TestHealthSaysHowToSignIn()
    {
        using var published = new TestHost();
        using var household = Development("Auth:PlayerBypass");

        (await published.CreateClient().GetStringAsync("/api/health"))
            .Should().Contain("\"signIn\":\"code\"");

        (await household.CreateClient().GetStringAsync("/api/health"))
            .Should().Contain("\"signIn\":\"choose\"");
    }

    /// <summary>
    /// A path that exists for other methods answers 405, not "this server is misconfigured".
    /// <para>
    /// The router answers a method it has no handler for with an endpoint of its own — a bare
    /// <c>Endpoint</c> rather than a <c>RouteEndpoint</c>, carrying no metadata, because nothing
    /// here mapped it. The gate used to read that as an endpoint somebody had forgotten to put on a
    /// surface, so every 405 under /api came back 500 with a message blaming the configuration, and
    /// wrote an error to the log to match. It cost an afternoon: a client calling an endpoint its
    /// server was too old to have was told the server was broken.
    /// </para>
    /// </summary>
    [Fact]
    public async Task TestAMethodWithNoHandlerIsNotAMisconfiguration()
    {
        using var host = new TestHost();

        // /api/health is mapped for GET and nothing else, and is public — so nothing about
        // authentication can be what answers this
        var response = await host.CreateClient().PutAsync("/api/health", new StringContent(""));

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        (await response.Content.ReadAsStringAsync()).Should().NotContain("misconfigured");
    }

    /// <summary>
    /// And a path that exists for no method at all is still a 404, which is the case the check
    /// above must not have widened into.
    /// </summary>
    [Fact]
    public async Task TestAPathThatIsNotThereIsStillNotFound()
    {
        using var host = new TestHost();

        var response = await host.CreateClient().GetAsync("/api/no-such-thing");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/api/puzzles")]
    [InlineData("/api/geometries")]
    [InlineData("/api/players")]
    [InlineData("/api/auth/me")]
    public async Task TestThePlayerSurfaceRefusesAStranger(string path)
    {
        using var host = new TestHost();

        var response = await host.CreateClient().GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TestAnUnknownSessionIsRefused()
    {
        using var host = new TestHost();
        var client = host.CreateClient();

        client.DefaultRequestHeaders.Add("Authorization", "Bearer not-a-token-anybody-was-given");

        var response = await client.GetAsync("/api/auth/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// With no Access configured there is no way to prove anything, so the admin surface is shut
    /// rather than open — and it says which of the two it is. 503 rather than 401, because the
    /// caller cannot fix a 401 by signing in: nothing they could send would work.
    /// </summary>
    [Theory]
    [InlineData("/api/accounts")]
    [InlineData("/api/rating/run")]
    [InlineData("/api/generation/run")]
    public async Task TestTheAdminSurfaceIsShutWhenNothingCanProveAnything(string path)
    {
        using var host = new TestHost();

        var response = await host.CreateClient().GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task TestADeleteOnTheCorpusRefusesAStranger()
    {
        using var host = new TestHost();

        var response = await host.CreateClient().DeleteAsync("/api/puzzles/anything");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    #endregion
    #region The bypasses

    [Theory]
    [InlineData("Auth:AdminBypass")]
    [InlineData("Auth:PlayerBypass")]
    public void TestABypassRefusesToStartOutsideDevelopment(string setting)
    {
        using var host = new TestHost("Production", new Dictionary<string, string?> { [setting] = "true" });

        // The host is built on the first request, so this is where it refuses.
        var starting = () => host.CreateClient();

        starting.Should().Throw<Exception>()
            .Which.ToString().Should().Contain(setting);
    }

    [Fact]
    public async Task TestTheAdminBypassWorksInDevelopment()
    {
        using var host = Development("Auth:AdminBypass");

        var response = await host.CreateClient().GetAsync("/api/accounts");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TestThePlayerBypassIsAnIdentity()
    {
        using var host = Development("Auth:PlayerBypass");

        var account = await host.AddAccountAsync("Player");

        var response = await host.AsChosenPlayer(account.Id).GetAsync("/api/auth/me");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TestThePlayerBypassRefusesSomebodyWhoIsNotThere()
    {
        using var host = Development("Auth:PlayerBypass");

        var response = await host.AsChosenPlayer("nobody").GetAsync("/api/auth/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Reading without saying who you are, which is what the player app does on its first render:
    /// it asks who plays here so that somebody can be picked. Through, but as nobody.
    /// </summary>
    [Fact]
    public async Task TestThePlayerBypassLetsTheRosterBeReadByNobody()
    {
        using var host = Development("Auth:PlayerBypass");

        var client = host.CreateClient();

        (await client.GetAsync("/api/players")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// A session this host never issued — the Pi's, left on localhost by signing in through the
    /// proxy — is ignored on the household machine rather than refused. There is no sign-in screen
    /// there, so a 401 locked out the roster, every collection, and with them the whole app.
    /// </summary>
    [Fact]
    public async Task TestThePlayerBypassIgnoresASessionItNeverIssued()
    {
        using var host = Development("Auth:PlayerBypass");

        var account = await host.AddAccountAsync("Player");
        var client = host.AsChosenPlayer(account.Id);
        client.DefaultRequestHeaders.Add("Authorization", "Bearer not-a-token-anybody-was-given");

        (await client.GetAsync("/api/players")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK,
            "the header is still who is sitting there");
    }

    /// <summary>
    /// The header is not a skeleton key: it is off unless configured, and the group it opens is the
    /// player one. A development machine with it on is still not an administrator.
    /// </summary>
    [Fact]
    public async Task TestThePlayerBypassIsNotAdmin()
    {
        using var host = Development("Auth:PlayerBypass");

        var account = await host.AddAccountAsync("Player", "player@example.com", isAdmin: true);

        var response = await host.AsChosenPlayer(account.Id).GetAsync("/api/accounts");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    #endregion
    #region Private and protected members

    private static TestHost Development(string setting) =>
        new("Development", new Dictionary<string, string?> { [setting] = "true" });

    /// <summary>Every endpoint the host maps under <c>/api</c>, one row per method.</summary>
    private static List<(string Route, string Method, Surface? Surface, string? Limit)> Api(TestHost host) =>
    [
        .. host.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api") == true)
            .SelectMany(endpoint =>
                (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => (
                    Route: $"{method} {endpoint.RoutePattern.RawText}",
                    Method: method,
                    Surface: endpoint.Metadata.GetMetadata<SurfaceMarker>()?.Surface,
                    Limit: endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName)))
    ];

    #endregion
}
