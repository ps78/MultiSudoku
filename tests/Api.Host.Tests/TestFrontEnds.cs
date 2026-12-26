using System.Net;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// How the host serves the player's solver: the WebAssembly the player downloads before it can
/// solve anything on the device. Megabytes of it, so it has to go out compressed, and kept for as
/// long as its name says it is the same file — and one file, <c>dotnet.js</c>, names all the rest
/// and must never be kept.
/// <para>
/// Served from a front end made here, through <c>Ui:Root</c>, rather than the built app: the
/// questions are about headers, and a fake engine of four small files asks them all.
/// </para>
/// </summary>
public sealed class TestFrontEnds : IDisposable
{
    #region Fields

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"multisudoku-ui-{Guid.NewGuid():N}");

    private static readonly byte[] _wasm = [0, 97, 115, 109, 1, 0, 0, 0];
    private static readonly byte[] _wasmBrotli = [11, 3, 128, 0, 97, 115, 109, 1, 0, 0, 0, 3];

    #endregion
    #region Constructors

    public TestFrontEnds()
    {
        string framework = Path.Combine(_root, "player", "engine", "_framework");
        Directory.CreateDirectory(framework);

        File.WriteAllText(Path.Combine(_root, "player", "index.html"), "<!doctype html><title>player</title>");
        File.WriteAllBytes(Path.Combine(framework, "System.abc123defg.wasm"), _wasm);
        File.WriteAllBytes(Path.Combine(framework, "System.abc123defg.wasm.br"), _wasmBrotli);
        File.WriteAllText(Path.Combine(framework, "dotnet.js"), "export const dotnet = {};");
        File.WriteAllBytes(Path.Combine(framework, "dotnet.js.br"), [1, 2, 3]);
    }

    #endregion
    #region Tests

    [Fact]
    public async Task TestAnEngineFileGoesOutAsItsBrotliCopyToABrowserThatTakesOne()
    {
        using var host = Host();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("Accept-Encoding", "gzip, deflate, br, zstd");

        var response = await client.GetAsync("/engine/_framework/System.abc123defg.wasm");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/wasm");
        response.Content.Headers.ContentEncoding.Should().Equal("br");
        response.Headers.Vary.Should().Contain("Accept-Encoding");
        (await response.Content.ReadAsByteArrayAsync()).Should().Equal(_wasmBrotli);
    }

    [Fact]
    public async Task TestAnEngineFileGoesOutAsItIsToABrowserThatDoesNotTakeBrotli()
    {
        using var host = Host();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("Accept-Encoding", "gzip");

        var response = await client.GetAsync("/engine/_framework/System.abc123defg.wasm");

        response.Content.Headers.ContentEncoding.Should().BeEmpty();
        (await response.Content.ReadAsByteArrayAsync()).Should().Equal(_wasm);
    }

    /// <summary>
    /// A fingerprinted file is the same bytes for as long as it has that name, so a year is safe;
    /// dotnet.js names the fingerprinted files, so keeping it would keep a whole old engine.
    /// </summary>
    [Fact]
    public async Task TestOnlyTheFingerprintedFilesMayBeKept()
    {
        using var host = Host();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("Accept-Encoding", "br");

        var fingerprinted = await client.GetAsync("/engine/_framework/System.abc123defg.wasm");
        var index = await client.GetAsync("/engine/_framework/dotnet.js");

        fingerprinted.Headers.CacheControl!.ToString().Should().Contain("immutable");
        index.Headers.CacheControl!.NoCache.Should().BeTrue();
        index.Content.Headers.ContentEncoding.Should().Equal("br");
        index.Content.Headers.ContentType!.MediaType.Should().Be("text/javascript");
    }

    /// <summary>
    /// A missing engine file is missing. Answered with the page instead, the runtime would be handed
    /// HTML where it expected WebAssembly, and report something about magic numbers.
    /// </summary>
    [Fact]
    public async Task TestAMissingEngineFileIsNotFoundRatherThanThePage()
    {
        using var host = Host();

        var response = await host.CreateClient().GetAsync("/engine/_framework/System.gone12345.wasm");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task TestACompressedCopyIsNotServedByItsOwnName()
    {
        using var host = Host();

        var response = await host.CreateClient().GetAsync("/engine/_framework/System.abc123defg.wasm.br");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    #endregion
    #region Helpers

    private TestHost Host() => new(settings: new() { ["Ui:Root"] = _root });

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    #endregion
}
