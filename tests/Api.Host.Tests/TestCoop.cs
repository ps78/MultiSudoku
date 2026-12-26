using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SudokuLib.Api.Services;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// Playing a board together, over HTTP — which is the only place the event stream exists at all.
/// <para>
/// <c>TestCoopLibrary</c> pins the rules: who may write where, what Undo takes back, when the solve
/// is filed. This pins the wiring: that a move one player posts arrives down the other player's
/// stream as it happens, and that a game is nobody's but the two people in it.
/// </para>
/// </summary>
public class TestCoop
{
    #region Fields

    private const string _mine = "player@example.com";
    private const string _theirs = "other@example.com";
    private const string _twin = "composed-twin-four";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    #endregion
    #region The stream

    [Fact]
    public async Task TestAMoveReachesTheOtherPlayerAsItIsMade()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await FriendsAsync(host);
        var game = await StartAsync(host, myClient, me, other);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var stream = await OpenAsync(theirClient, other, game.Id, timeout.Token);

        var snapshot = await NextAsync(stream, timeout.Token);
        snapshot.Kind.Should().Be("snapshot");
        snapshot.Game!.Id.Should().Be(game.Id);
        snapshot.Status!.Present.Should().Equal(other);

        // a cell in the half that is mine — any one that is not a clue
        int cell = MyEmptyCell(host, game, me);

        var moved = await myClient.PostAsJsonAsync(
            $"/api/players/{me}/coop/{game.Id}/moves",
            new CoopMoveRequestDto([new CoopCellDto(cell, "0", "12")]));

        moved.StatusCode.Should().Be(HttpStatusCode.OK);

        var change = await NextAsync(stream, timeout.Token);
        change.Kind.Should().Be("change");
        change.By.Should().Be(me);
        change.Cells.Should().Equal(new CoopCellDto(cell, "0", "12"));
        change.Status!.Version.Should().Be(snapshot.Status.Version + 1);
    }

    [Fact]
    public async Task TestLeavingIsHeardByTheOtherPlayerWhoCarriesOn()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await FriendsAsync(host);
        var game = await StartAsync(host, myClient, me, other);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var stream = await OpenAsync(myClient, me, game.Id, timeout.Token);
        (await NextAsync(stream, timeout.Token)).Kind.Should().Be("snapshot");

        (await theirClient.DeleteAsync($"/api/players/{other}/coop/{game.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var left = await NextAsync(stream, timeout.Token);
        left.Kind.Should().Be("status");
        left.Status!.Left.Should().Equal(other);

        // the game is still there, for me to play and for them to come back to
        (await myClient.GetAsync($"/api/players/{me}/coop/{game.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var back = await theirClient.PutAsync($"/api/players/{other}/coop/{game.Id}", null);
        back.StatusCode.Should().Be(HttpStatusCode.OK);
        (await back.Content.ReadFromJsonAsync<CoopGameDto>(_json))!.Status.Left.Should().BeEmpty();
    }

    [Fact]
    public async Task TestTheGameEndsWhenTheSecondOfTheTwoLeaves()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await FriendsAsync(host);
        var game = await StartAsync(host, myClient, me, other);

        (await theirClient.DeleteAsync($"/api/players/{other}/coop/{game.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await myClient.DeleteAsync($"/api/players/{me}/coop/{game.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await myClient.GetAsync($"/api/players/{me}/coop/{game.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await theirClient.GetAsync($"/api/players/{other}/coop/{game.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    #endregion
    #region Who may

    [Fact]
    public async Task TestAGameIsNobodyElsesToFollowOrToMoveIn()
    {
        using var host = new TestHost();
        var (me, other, myClient, _) = await FriendsAsync(host);
        var game = await StartAsync(host, myClient, me, other);

        var stranger = await host.AddAccountAsync("A Stranger", "stranger@example.com");
        var strangerClient = await host.SignInAsync("stranger@example.com");

        // a game is only there for the two people in it
        (await strangerClient.GetAsync($"/api/players/{stranger.Id}/coop/{game.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await strangerClient.GetAsync($"/api/players/{stranger.Id}/coop/{game.Id}/events"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // and nobody acts as somebody else in it, whoever they are
        (await strangerClient.PostAsJsonAsync($"/api/players/{me}/coop/{game.Id}/moves",
                new CoopMoveRequestDto([])))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await host.CreateClient().GetAsync($"/api/players/{me}/coop"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TestWritingInTheOtherPlayersHalfIsRefused()
    {
        using var host = new TestHost();
        var (me, other, myClient, _) = await FriendsAsync(host);
        var game = await StartAsync(host, myClient, me, other);

        int theirs = MyEmptyCell(host, game, other);

        (await myClient.PostAsJsonAsync($"/api/players/{me}/coop/{game.Id}/moves",
                new CoopMoveRequestDto([new CoopCellDto(theirs, "1", "")])))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task TestOnlyAFriendCanBeAsked()
    {
        using var host = new TestHost();

        var me = await host.AddAccountAsync("Player", _mine);
        var other = await host.AddAccountAsync("Somebody Else", _theirs);
        var myClient = await host.SignInAsync(_mine);
        string puzzleId = await StorePuzzleAsync(host);

        (await myClient.PostAsJsonAsync($"/api/players/{me.Id}/coop",
                new CoopInviteRequestDto(puzzleId, other.Id)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    #endregion
    #region Private and protected members

    private static async Task<(string Me, string Other, HttpClient MyClient, HttpClient TheirClient)>
        FriendsAsync(TestHost host)
    {
        var me = await host.AddAccountAsync("Player", _mine);
        var other = await host.AddAccountAsync("Somebody Else", _theirs);

        var myClient = await host.SignInAsync(_mine);
        var theirClient = await host.SignInAsync(_theirs);

        (await myClient.PutAsync($"/api/players/{me.Id}/friends/{other.Id}", null)).EnsureSuccessStatusCode();
        (await theirClient.PutAsync($"/api/players/{other.Id}/friends/{me.Id}", null)).EnsureSuccessStatusCode();

        return (me.Id, other.Id, myClient, theirClient);
    }

    private static async Task<CoopGameDto> StartAsync(TestHost host, HttpClient client, string me, string other)
    {
        string puzzleId = await StorePuzzleAsync(host);

        var asked = await client.PostAsJsonAsync($"/api/players/{me}/coop", new CoopInviteRequestDto(puzzleId, other));
        asked.EnsureSuccessStatusCode();

        return (await asked.Content.ReadFromJsonAsync<CoopGameDto>(_json))!;
    }

    /// <summary>
    /// A puzzle on two grids, put in the store through the services: making a shape and saving a
    /// puzzle are admin endpoints, and a test about playing should not have to get past that gate.
    /// One clue is enough — the game only needs an answer to check against, and has one.
    /// </summary>
    private static async Task<string> StorePuzzleAsync(TestHost host)
    {
        using var scope = host.Services.CreateScope();
        var services = scope.ServiceProvider;

        var catalog = services.GetRequiredService<GeometryCatalog>();

        if (!catalog.Contains(_twin))
            await services.GetRequiredService<GeometryEditor>().ComposeAsync(new ComposedShapeRequestDto(
                "Twin four", new PointDto(2, 2), [new PointDto(0, 0), new PointDto(2, 2)]));

        int cells = catalog.GetSummary(_twin).CellCount;

        var saved = await services.GetRequiredService<LibraryEditor>().SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto(_twin, "1" + new string('0', cells - 1)));

        return saved.Id;
    }

    /// <summary>An empty cell only <paramref name="playerId"/> may write in.</summary>
    private static int MyEmptyCell(TestHost host, CoopGameDto game, string playerId)
    {
        var grids = (game.Host.Id == playerId ? game.Host : game.Guest).Grids.ToHashSet();

        return host.Services.GetRequiredService<GeometryCatalog>().GetGeometry(_twin).Cells
            .First(cell => game.Clues[cell.Id] == '0' && cell.GridIds.All(grids.Contains))
            .Id;
    }

    private static async Task<StreamReader> OpenAsync(
        HttpClient client, string playerId, string gameId, CancellationToken token)
    {
        var response = await client.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, $"/api/players/{playerId}/coop/{gameId}/events"),
            HttpCompletionOption.ResponseHeadersRead,
            token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/event-stream");

        return new StreamReader(await response.Content.ReadAsStreamAsync(token));
    }

    /// <summary>The next event down a stream, skipping the comments it keeps itself alive with.</summary>
    private static async Task<CoopEventDto> NextAsync(StreamReader stream, CancellationToken token)
    {
        while (await stream.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
                return JsonSerializer.Deserialize<CoopEventDto>(line["data: ".Length..], _json)!;
        }

        throw new EndOfStreamException("The stream ended before another event arrived.");
    }

    #endregion
}
