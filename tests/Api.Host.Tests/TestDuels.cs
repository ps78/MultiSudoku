using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SudokuLib.Api.Services;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// Duels over HTTP, which is the only place the event stream exists.
/// <para>
/// <c>TestDuelLibrary</c> pins the rules — who may race on what, who wins, what leaving costs. This
/// pins the wiring: that what one player does reaches the other's stream as it happens, that a
/// refusal is a 409 the challenge screen can read out, and that a duel is nobody else's.
/// </para>
/// </summary>
public class TestDuels
{
    #region Fields

    private const string _mine = "player@example.com";
    private const string _theirs = "other@example.com";
    private const string _nine = "standard-9x9";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    #endregion
    #region The stream

    [Fact]
    public async Task TestTheOtherPlayersProgressArrivesAsTheyPlay()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await FriendsAsync(host);
        var (duel, clues) = await ChallengeAsync(host, myClient, me, other);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var stream = await OpenAsync(myClient, me, duel.Id, timeout.Token);

        (await NextAsync(stream, timeout.Token)).State.Should().Be("invited");

        (await theirClient.PutAsync($"/api/players/{other}/duels/{duel.Id}", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var counting = await NextAsync(stream, timeout.Token);
        counting.State.Should().Be("countdown");
        counting.StartsInMs.Should().BePositive();

        // the count is real time here; a report a little before the start is taken, one well before is not
        await Task.Delay(DuelLibrary.Countdown - DuelLibrary.EarlyAllowance + TimeSpan.FromMilliseconds(200), timeout.Token);

        var board = clues.ToCharArray();
        board[Array.IndexOf(board, '0')] = '5';

        (await theirClient.PostAsJsonAsync($"/api/players/{other}/duels/{duel.Id}/board",
                new DuelBoardRequestDto(new string(board)), timeout.Token))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var moved = await NextAsync(stream, timeout.Token);
        moved.Opponent.Filled.Should().Be(1);
        moved.Challenger.Filled.Should().Be(0);
    }

    [Fact]
    public async Task TestLeavingIsAForfeitTheOtherHears()
    {
        using var host = new TestHost();
        var (me, other, myClient, theirClient) = await FriendsAsync(host);
        var (duel, _) = await ChallengeAsync(host, myClient, me, other);
        (await theirClient.PutAsync($"/api/players/{other}/duels/{duel.Id}", null)).EnsureSuccessStatusCode();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var stream = await OpenAsync(myClient, me, duel.Id, timeout.Token);
        (await NextAsync(stream, timeout.Token)).State.Should().Be("countdown");

        (await theirClient.DeleteAsync($"/api/players/{other}/duels/{duel.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var over = await NextAsync(stream, timeout.Token);
        over.State.Should().Be("over");
        over.Outcome.Should().Be("forfeit");
        over.WinnerId.Should().Be(me);
    }

    #endregion
    #region Who may

    [Fact]
    public async Task TestAPuzzleAlreadySolvedIsRefusedWithAReason()
    {
        using var host = new TestHost();
        var (me, other, myClient, _) = await FriendsAsync(host);
        var (puzzleId, _) = await StorePuzzleAsync(host);

        (await myClient.PostAsJsonAsync($"/api/players/{me}/results",
                new RecordSolveRequestDto(puzzleId, 60_000, 0)))
            .EnsureSuccessStatusCode();

        var refused = await myClient.PostAsJsonAsync($"/api/players/{me}/duels", new DuelChallengeRequestDto(puzzleId, other));

        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("already solved");
    }

    [Fact]
    public async Task TestADuelIsNobodyElses()
    {
        using var host = new TestHost();
        var (me, other, myClient, _) = await FriendsAsync(host);
        var (duel, _) = await ChallengeAsync(host, myClient, me, other);

        var stranger = await host.AddAccountAsync("A Stranger", "stranger@example.com");
        var strangerClient = await host.SignInAsync("stranger@example.com");

        (await strangerClient.GetAsync($"/api/players/{stranger.Id}/duels/{duel.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await strangerClient.GetAsync($"/api/players/{stranger.Id}/duels/{duel.Id}/events"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await strangerClient.DeleteAsync($"/api/players/{me}/duels/{duel.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await host.CreateClient().GetAsync($"/api/players/{me}/duels"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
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

    private static async Task<(DuelDto Duel, string Clues)> ChallengeAsync(
        TestHost host, HttpClient client, string me, string other)
    {
        var (puzzleId, clues) = await StorePuzzleAsync(host);

        var asked = await client.PostAsJsonAsync($"/api/players/{me}/duels", new DuelChallengeRequestDto(puzzleId, other));
        asked.EnsureSuccessStatusCode();

        return ((await asked.Content.ReadFromJsonAsync<DuelDto>(_json))!, clues);
    }

    /// <summary>
    /// A 9x9 with one clue, put in the store through the services, since saving a puzzle is an admin
    /// endpoint. The duel only needs an answer to judge against, and has one.
    /// </summary>
    private static async Task<(string Id, string Clues)> StorePuzzleAsync(TestHost host)
    {
        using var scope = host.Services.CreateScope();
        string clues = "1" + new string('0', 80);

        var saved = await scope.ServiceProvider.GetRequiredService<LibraryEditor>().SavePuzzleAsync(
            LibraryEditor.DefaultUserCollectionId, new SavePuzzleRequestDto(_nine, clues));

        return (saved.Id, clues);
    }

    private static async Task<StreamReader> OpenAsync(
        HttpClient client, string playerId, string duelId, CancellationToken token)
    {
        var response = await client.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, $"/api/players/{playerId}/duels/{duelId}/events"),
            HttpCompletionOption.ResponseHeadersRead,
            token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/event-stream");

        return new StreamReader(await response.Content.ReadAsStreamAsync(token));
    }

    /// <summary>The next duel down a stream, skipping the comments it keeps itself alive with.</summary>
    private static async Task<DuelDto> NextAsync(StreamReader stream, CancellationToken token)
    {
        while (await stream.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
                return JsonSerializer.Deserialize<DuelDto>(line["data: ".Length..], _json)!;
        }

        throw new EndOfStreamException("The stream ended before another event arrived.");
    }

    #endregion
}
