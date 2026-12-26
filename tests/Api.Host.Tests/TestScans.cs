using System.Net;
using System.Net.Http.Json;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// Keeping a scanned puzzle, asked over HTTP: the gates are only visible from out here.
/// <para>
/// <c>TestScanLibrary</c> pins what is kept and why. This pins who may keep and read: keeping is
/// first-person like recording a solve, the list is your own circle's, and a kept scan is a puzzle
/// the ordinary <c>GET /puzzles/{id}</c> finds — which is what makes it playable at all.
/// </para>
/// </summary>
public class TestScans
{
    #region Fields

    private const string _puzzle =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    #endregion
    #region Tests

    [Fact]
    public async Task TestAKeptScanIsOpenedByIdLikeAnyOtherPuzzle()
    {
        using var host = new TestHost();
        var me = await host.AddAccountAsync("Player", "player@example.com");
        var client = await host.SignInAsync("player@example.com");

        var response = await client.PostAsJsonAsync(
            $"/api/players/{me.Id}/scans", new ScanRequestDto("standard-9x9", _puzzle, "Zeit"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var kept = (await response.Content.ReadFromJsonAsync<ScanResultDto>())!;
        kept.Outcome.Should().Be("kept");

        var puzzle = await client.GetFromJsonAsync<PuzzleDto>($"/api/puzzles/{kept.PuzzleId}");
        puzzle!.Id.Should().Be(kept.PuzzleId);
        puzzle.Label.Should().Be("Zeit");

        var list = await client.GetFromJsonAsync<List<ScannedPuzzleDto>>($"/api/players/{me.Id}/scans");
        list.Should().ContainSingle().Which.PuzzleId.Should().Be(kept.PuzzleId);
    }

    [Fact]
    public async Task TestKeepingAndReadingAreFirstPerson()
    {
        using var host = new TestHost();
        await host.AddAccountAsync("Player", "player@example.com");
        var other = await host.AddAccountAsync("Somebody Else", "other@example.com");
        var client = await host.SignInAsync("player@example.com");

        (await client.PostAsJsonAsync($"/api/players/{other.Id}/scans", new ScanRequestDto("standard-9x9", _puzzle)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await client.GetAsync($"/api/players/{other.Id}/scans"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await client.PatchAsJsonAsync($"/api/players/{other.Id}/scans/0000000000000000", new ScanLabelRequestDto("x")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await client.DeleteAsync($"/api/players/{other.Id}/scans/0000000000000000"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TestADeletedScanIsGoneFromTheListAndTheLibrary()
    {
        using var host = new TestHost();
        var me = await host.AddAccountAsync("Player", "player@example.com");
        var client = await host.SignInAsync("player@example.com");

        var kept = (await (await client.PostAsJsonAsync(
            $"/api/players/{me.Id}/scans", new ScanRequestDto("standard-9x9", _puzzle)))
            .Content.ReadFromJsonAsync<ScanResultDto>())!;

        (await client.DeleteAsync($"/api/players/{me.Id}/scans/{kept.PuzzleId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.GetFromJsonAsync<List<ScannedPuzzleDto>>($"/api/players/{me.Id}/scans")).Should().BeEmpty();
        (await client.GetAsync($"/api/puzzles/{kept.PuzzleId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.DeleteAsync($"/api/players/{me.Id}/scans/{kept.PuzzleId}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound, "there is nothing of yours left to delete");
    }

    [Fact]
    public async Task TestAnAmbiguousScanIsABadRequest()
    {
        using var host = new TestHost();
        var me = await host.AddAccountAsync("Player", "player@example.com");
        var client = await host.SignInAsync("player@example.com");

        var response = await client.PostAsJsonAsync(
            $"/api/players/{me.Id}/scans", new ScanRequestDto("standard-9x9", "530070000" + new string('0', 72)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TestAStrangerCannotKeepAnything()
    {
        using var host = new TestHost();

        (await host.CreateClient().PostAsJsonAsync("/api/players/player/scans", new ScanRequestDto("standard-9x9", _puzzle)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    #endregion
}
