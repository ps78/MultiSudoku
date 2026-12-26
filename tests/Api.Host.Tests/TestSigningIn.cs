using System.Net;
using System.Net.Http.Json;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// Signing in over HTTP, and what a session is then allowed to do.
/// <para>
/// <c>TestAuthService</c> already pins what a code and a session are worth; none of that is repeated
/// here. What is asserted here is only what the host adds: that the flow works end to end over the
/// wire, that the session travels both ways it is supposed to, and that a solve can only be recorded
/// by the person who did it — which is the hole the whole plan is named after, and which no test
/// below the host could have caught, because the route id was never checked against anything.
/// </para>
/// </summary>
public class TestSigningIn
{
    #region Fields

    private const string _address = "player@example.com";

    #endregion
    #region Signing in

    [Fact]
    public async Task TestAnInvitedAddressCanSignInAndIsThenSomebody()
    {
        using var host = new TestHost();

        var account = await host.AddAccountAsync("Player", _address);
        var client = await host.SignInAsync(_address);

        var response = await client.GetAsync("/api/auth/me");

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var player = await response.Content.ReadFromJsonAsync<PlayerDto>();

        player!.Id.Should().Be(account.Id);
    }

    /// <summary>
    /// The same session, arriving the other way. A browser never handles the token — it is written
    /// as an HttpOnly cookie by the response that issued it — so the cookie path is the one the
    /// player app will actually use, and it would be a poor thing to leave untested.
    /// </summary>
    [Fact]
    public async Task TestTheSessionAlsoTravelsAsACookie()
    {
        using var host = new TestHost();

        await host.AddAccountAsync("Player", _address);

        var client = host.CreateClient();

        await client.PostAsJsonAsync("/api/auth/request", new SignInRequestDto(_address));

        var verified = await client.PostAsJsonAsync("/api/auth/verify",
            new VerifyRequestDto(_address, host.CodeFor(_address)));

        verified.StatusCode.Should().Be(HttpStatusCode.OK);

        string cookie = verified.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith(SessionCookie.Name));

        cookie.Should().Contain("httponly", "a token JavaScript can read is a token XSS can take");

        var fresh = host.CreateClient();

        fresh.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);

        (await fresh.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// The cookie is marked Secure when the browser's leg was HTTPS, even though this host's own leg
    /// was not.
    /// <para>
    /// Behind a tunnel the two differ: cloudflared terminates TLS at the edge and speaks plain HTTP
    /// to the container, so the connection this process sees is not the connection the player has.
    /// Deciding from the socket would drop the one attribute that stops a session cookie ever being
    /// sent in the clear — on exactly the deployment where it crosses the internet.
    /// </para>
    /// </summary>
    [Fact]
    public async Task TestTheSessionCookieIsSecureBehindATunnel()
    {
        using var host = new TestHost();

        await host.AddAccountAsync("Player", _address);

        var client = host.CreateClient();

        // what cloudflared puts on every request it forwards
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        await client.PostAsJsonAsync("/api/auth/request", new SignInRequestDto(_address));

        var verified = await client.PostAsJsonAsync("/api/auth/verify",
            new VerifyRequestDto(_address, host.CodeFor(_address)));

        string cookie = verified.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith(SessionCookie.Name));

        cookie.Should().Contain("secure", "the player's connection was https even though this one was not");
    }

    [Fact]
    public async Task TestSigningOutEndsTheSession()
    {
        using var host = new TestHost();

        await host.AddAccountAsync("Player", _address);

        var client = await host.SignInAsync(_address);

        (await client.PostAsync("/api/auth/logout", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// An address nobody invited is answered exactly as an invited one is, and no mail is sent. The
    /// endpoint is public, so anything that told the two apart would be a way to find out who plays
    /// here by typing addresses at it.
    /// </summary>
    [Fact]
    public async Task TestAnUninvitedAddressIsAnsweredTheSameAndMailedNothing()
    {
        using var host = new TestHost();

        var response = await host.CreateClient()
            .PostAsJsonAsync("/api/auth/request", new SignInRequestDto("stranger@example.com"));

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        host.Mail.Messages.Should().BeEmpty();
    }

    /// <summary>
    /// A provider that has stopped accepting must not change what the endpoint says.
    /// <para>
    /// This is the one that would actually happen: a key expires, or an allowlist turns itself on,
    /// and suddenly an address that plays here answers differently from one that does not. Over the
    /// wire the two are indistinguishable, which is the whole design — so they are asserted to be
    /// the same response, not merely both successful.
    /// </para>
    /// </summary>
    [Fact]
    public async Task TestAProviderThatRefusesCannotBeUsedToFindWhoPlaysHere()
    {
        using var host = new TestHost();

        await host.AddAccountAsync("Player", _address);

        host.Mail.Refuses = true;

        var client = host.CreateClient();

        var invited = await client.PostAsJsonAsync("/api/auth/request", new SignInRequestDto(_address));
        var stranger = await client.PostAsJsonAsync(
            "/api/auth/request", new SignInRequestDto("nobody@example.com"));

        invited.StatusCode.Should().Be(HttpStatusCode.NoContent);
        invited.StatusCode.Should().Be(stranger.StatusCode);
    }

    /// <summary>
    /// And the code that could not be sent still works, which is what makes
    /// <c>multisudoku accounts code</c> a way in rather than a consolation.
    /// </summary>
    [Fact]
    public async Task TestACodeThatCouldNotBeSentStillSignsSomebodyIn()
    {
        using var host = new TestHost();

        await host.AddAccountAsync("Player", _address);

        host.Mail.Refuses = true;

        await host.CreateClient().PostAsJsonAsync("/api/auth/request", new SignInRequestDto(_address));

        // what an administrator would read out of the store, made the same way the CLI makes one
        string code = await host.IssueCodeAsync(_address);

        var response = await host.CreateClient().PostAsJsonAsync(
            "/api/auth/verify", new VerifyRequestDto(_address, code));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// The per-address limit lives in <c>AuthService</c>, where the address is known. This is the
    /// other half, and it is the half that matters for an endpoint anybody can reach: one source
    /// cannot work through a thousand addresses, whether or not any of them is here.
    /// </summary>
    [Fact]
    public async Task TestAskingForCodesIsLimitedPerCaller()
    {
        using var host = new TestHost();
        var client = host.CreateClient();

        var codes = new List<HttpStatusCode>();

        for (int attempt = 0; attempt < 12; attempt++)
        {
            var response = await client.PostAsJsonAsync(
                "/api/auth/request", new SignInRequestDto($"nobody-{attempt}@example.com"));

            codes.Add(response.StatusCode);
        }

        codes.Should().Contain(HttpStatusCode.TooManyRequests);
        codes.Take(10).Should().AllBeEquivalentTo(HttpStatusCode.NoContent);
    }

    #endregion
    #region Recording a solve

    [Fact]
    public async Task TestASolveCannotBeRecordedForSomebodyElse()
    {
        using var host = new TestHost();

        await host.AddAccountAsync("Player", _address);

        var other = await host.AddAccountAsync("Somebody Else", "other@example.com");
        var client = await host.SignInAsync(_address);

        var response = await client.PostAsJsonAsync(
            $"/api/players/{other.Id}/results", new RecordSolveRequestDto("any-puzzle", 1000, 0));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// And the same rule does not block the first-person case. The store here is empty, so a solve
    /// of a puzzle that does not exist is as far as this can get — but "not 403" is the whole claim,
    /// and it is the claim that would fail if the check were written the wrong way round.
    /// </summary>
    [Fact]
    public async Task TestASolveCanBeRecordedForYourself()
    {
        using var host = new TestHost();

        var account = await host.AddAccountAsync("Player", _address);
        var client = await host.SignInAsync(_address);

        var response = await client.PostAsJsonAsync(
            $"/api/players/{account.Id}/results", new RecordSolveRequestDto("no-such-puzzle", 1000, 0));

        response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TestASolveCannotBeRecordedByAStranger()
    {
        using var host = new TestHost();

        var account = await host.AddAccountAsync("Player", _address);

        var response = await host.CreateClient().PostAsJsonAsync(
            $"/api/players/{account.Id}/results", new RecordSolveRequestDto("any-puzzle", 1000, 0));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Reading is not first-person — a leaderboard is a list of other people — but it is not open
    /// to everybody either: somebody's solves are for them and their friends. What a friend gets is
    /// in <see cref="TestFriends"/>.
    /// </summary>
    [Fact]
    public async Task TestAStrangersResultsCannotBeRead()
    {
        using var host = new TestHost();

        await host.AddAccountAsync("Player", _address);

        var other = await host.AddAccountAsync("Somebody Else", "other@example.com");
        var client = await host.SignInAsync(_address);

        var response = await client.GetAsync($"/api/players/{other.Id}/results");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    #endregion
    #region Keeping a restore point

    /// <summary>
    /// Unlike a result, reading is first-person too: a half-finished grid is nobody else's business,
    /// and there is no leaderboard that needs it.
    /// </summary>
    [Fact]
    public async Task TestSomebodyElsesRestorePointCannotBeReadOrWritten()
    {
        using var host = new TestHost();

        await host.AddAccountAsync("Player", _address);

        var other = await host.AddAccountAsync("Somebody Else", "other@example.com");
        var client = await host.SignInAsync(_address);

        string path = $"/api/players/{other.Id}/restore-points/any-puzzle";

        (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await client.PutAsJsonAsync(path, new SaveRestorePointRequestDto("0", [""])))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// And your own is reachable both ways. Nothing has been saved, so the read is the "nothing here"
    /// answer; the store is empty, so the write gets as far as not finding the puzzle — which is
    /// "not 403", the claim that would fail if the check were the wrong way round.
    /// </summary>
    [Fact]
    public async Task TestYourOwnRestorePointIsYours()
    {
        using var host = new TestHost();

        var account = await host.AddAccountAsync("Player", _address);
        var client = await host.SignInAsync(_address);

        string path = $"/api/players/{account.Id}/restore-points/no-such-puzzle";

        (await client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.PutAsJsonAsync(path, new SaveRestorePointRequestDto("0", [""])))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task TestAStrangerHasNoRestorePoints()
    {
        using var host = new TestHost();

        var account = await host.AddAccountAsync("Player", _address);

        var response = await host.CreateClient()
            .GetAsync($"/api/players/{account.Id}/restore-points/any-puzzle");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    #endregion
}
