using System.Net;
using System.Net.Http.Json;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// Friends, and what being one lets somebody see — asked over HTTP, because who may read whose
/// solves is decided by which checks an endpoint runs, and that is only visible from out here.
/// <para>
/// <c>TestFriendLibrary</c> pins what a friendship is. This pins what the host does with one: a
/// friend's solves open up, a stranger's stay shut, and a game in progress stays its player's own
/// whoever they are friends with.
/// </para>
/// </summary>
public class TestFriends
{
    #region Fields

    private const string _mine = "player@example.com";
    private const string _theirs = "other@example.com";

    #endregion
    #region Seeing solves

    [Fact]
    public async Task TestAFriendsResultsCanBeRead()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await TwoPlayersAsync(host);

        await Befriend(myClient, me, theirClient, other);

        (await myClient.GetAsync($"/api/players/{other}/results")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await theirClient.GetAsync($"/api/players/{me}/results")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TestARequestNobodyHasAnsweredOpensNothing()
    {
        using var host = new TestHost();
        var (me, other, myClient, _) = await TwoPlayersAsync(host);

        (await myClient.PutAsync($"/api/players/{me}/friends/{other}", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await myClient.GetAsync($"/api/players/{other}/results"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TestTheRosterIsYouAndYourFriends()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await TwoPlayersAsync(host);
        await host.AddAccountAsync("A Stranger", "stranger@example.com");

        (await Roster(myClient)).Should().Equal(me);

        await Befriend(myClient, me, theirClient, other);

        (await Roster(myClient)).Should().BeEquivalentTo([me, other]);
    }

    [Fact]
    public async Task TestAStrangerCannotBeLookedUpByIdButCanBeFound()
    {
        using var host = new TestHost();
        var (me, other, myClient, _) = await TwoPlayersAsync(host);

        (await myClient.GetAsync($"/api/players/{other}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // found by the whole address, and answered with a name — never with the address
        var found = await myClient.GetStringAsync($"/api/players/{me}/friends/search?q={_theirs}");

        found.Should().Contain(other);
        found.Should().NotContain(_theirs);
    }

    [Fact]
    public async Task TestTheCirclesSolvesAreYoursToReadAndNobodyElses()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await TwoPlayersAsync(host);

        (await myClient.GetAsync($"/api/players/{me}/circle/results")).StatusCode.Should().Be(HttpStatusCode.OK);

        // somebody else's circle is theirs to read, even a friend's: it would show you their friends
        await Befriend(myClient, me, theirClient, other);
        (await myClient.GetAsync($"/api/players/{other}/circle/results"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await host.CreateClient().GetAsync($"/api/players/{me}/circle/results"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TestDrawingAroundAStrangersSolvesIsRefused()
    {
        using var host = new TestHost();
        var (me, other, myClient, _) = await TwoPlayersAsync(host);

        (await myClient.GetAsync($"/api/puzzles/random?unsolvedBy={other}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // and your own is no business of anybody's but yours — answered, with nothing to draw from
        (await myClient.GetAsync($"/api/puzzles/random?unsolvedBy={me}"))
            .StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    #endregion
    #region First-person, whatever the friendship

    [Fact]
    public async Task TestSomebodyElsesFriendshipsAreNotYoursToChange()
    {
        using var host = new TestHost();
        var (me, other, myClient, _) = await TwoPlayersAsync(host);

        (await myClient.GetAsync($"/api/players/{other}/friends")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await myClient.PutAsync($"/api/players/{other}/friends/{me}", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await myClient.DeleteAsync($"/api/players/{other}/friends/{me}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await myClient.GetAsync($"/api/players/{other}/friends/search?q=pa")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TestAFriendsGamesInProgressAreStillTheirsAlone()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await TwoPlayersAsync(host);

        await Befriend(myClient, me, theirClient, other);

        string games = $"/api/players/{other}/games";

        (await myClient.GetAsync(games)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await myClient.GetAsync($"{games}/any-puzzle")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await myClient.PutAsJsonAsync($"{games}/any-puzzle", new SaveGameRequestDto("x", "0", [""])))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await myClient.DeleteAsync($"{games}/any-puzzle")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// And your own are reachable every way. The store is empty, so the write gets as far as not
    /// finding the puzzle — "not 403" is the claim that would fail if the check were backwards.
    /// </summary>
    [Fact]
    public async Task TestYourOwnGamesAreYours()
    {
        using var host = new TestHost();

        var account = await host.AddAccountAsync("Player", _mine);
        var client = await host.SignInAsync(_mine);

        string games = $"/api/players/{account.Id}/games";

        (await client.GetFromJsonAsync<List<SavedGameSummaryDto>>(games)).Should().BeEmpty();
        (await client.GetAsync($"{games}/no-such-puzzle")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PutAsJsonAsync($"{games}/no-such-puzzle", new SaveGameRequestDto("x", "0", [""])))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.DeleteAsync($"{games}/no-such-puzzle")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task TestAStrangerHasNoGamesAndNoFriends()
    {
        using var host = new TestHost();

        var account = await host.AddAccountAsync("Player", _mine);
        var stranger = host.CreateClient();

        (await stranger.GetAsync($"/api/players/{account.Id}/games")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await stranger.GetAsync($"/api/players/{account.Id}/friends")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    #endregion
    #region Private and protected members

    /// <summary>Two invited players, each signed in on a client of their own.</summary>
    private static async Task<(string Me, string Other, HttpClient MyClient, HttpClient TheirClient)>
        TwoPlayersAsync(TestHost host)
    {
        var me = await host.AddAccountAsync("Player", _mine);
        var other = await host.AddAccountAsync("Somebody Else", _theirs);

        return (me.Id, other.Id, await host.SignInAsync(_mine), await host.SignInAsync(_theirs));
    }

    /// <summary>One asks, the other asks back — which is how a friendship is made over the wire.</summary>
    private static async Task Befriend(HttpClient oneClient, string one, HttpClient otherClient, string other)
    {
        (await oneClient.PutAsync($"/api/players/{one}/friends/{other}", null)).EnsureSuccessStatusCode();

        var answered = await otherClient.PutAsync($"/api/players/{other}/friends/{one}", null);
        answered.EnsureSuccessStatusCode();

        (await answered.Content.ReadFromJsonAsync<PlayerRelationDto>())!
            .Relation.Should().Be(FriendRelation.Friend);
    }

    private static async Task<List<string>> Roster(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<List<PlayerDto>>("/api/players"))!.Select(p => p.Id)];

    #endregion
}
