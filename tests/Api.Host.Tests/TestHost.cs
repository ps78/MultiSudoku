using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SudokuLib.Api.Services;
using SudokuLib.Data;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// The host, started for real and answered over HTTP.
/// <para>
/// Everything phase 3 added is wiring — which group an endpoint was mapped onto, what a filter does
/// before it, what the framework does with a cookie. None of that is visible from a test that calls
/// a service directly, which is why the 600-odd tests in <c>Api.Tests</c> could not have caught an
/// endpoint left in the wrong group, and why this project exists. It asks the only question that
/// matters here: what does a stranger get back?
/// </para>
/// <para>
/// Each instance gets its own pair of database files and deletes them afterwards, the way
/// <c>Data.Tests</c> does. Sharing one would make the rate limiter — which counts per host, not per
/// test — a source of order-dependent failures.
/// </para>
/// </summary>
public sealed class TestHost : WebApplicationFactory<Program>
{
    #region Fields

    private readonly string _environment;
    private readonly Dictionary<string, string?> _settings;
    private readonly string _corpusPath;
    private readonly string _userPath;

    #endregion
    #region Constructors

    /// <param name="environment">
    /// Production by default, because that is the shape being asserted about. A test that wants a
    /// bypass has to say Development, which is exactly the condition the host enforces.
    /// </param>
    /// <param name="settings">Configuration this host is started with, e.g. <c>Auth:AdminBypass</c>.</param>
    public TestHost(string environment = "Production", Dictionary<string, string?>? settings = null)
    {
        _environment = environment;
        _settings = settings ?? [];

        string stem = Path.Combine(Path.GetTempPath(), $"multisudoku-host-{Guid.NewGuid():N}");

        _corpusPath = $"{stem}.db";
        _userPath = $"{stem}.user.db";
    }

    #endregion
    #region Public properties and methods

    /// <summary>Every message the host tried to send, in order.</summary>
    public RecordingMailSender Mail { get; } = new();

    /// <summary>
    /// Puts somebody in the store without going through the API.
    /// <para>
    /// Through the service rather than over HTTP on purpose: creating an account is an admin
    /// endpoint, and a test about the player surface should not have to get past the admin gate to
    /// arrange its subject.
    /// </para>
    /// </summary>
    public async Task<AccountDto> AddAccountAsync(string name, string? email = null, bool isAdmin = false)
    {
        using var scope = Services.CreateScope();

        return await scope.ServiceProvider.GetRequiredService<AccountEditor>()
            .CreateAsync(new AccountRequestDto(name, email, isAdmin));
    }

    /// <summary>
    /// Signs in over HTTP, the whole way: ask for a code, read it out of the mail that was sent, and
    /// offer it back. Returns a client that carries the session as a bearer token.
    /// </summary>
    public async Task<HttpClient> SignInAsync(string email)
    {
        var client = CreateClient();

        var requested = await client.PostAsJsonAsync("/api/auth/request", new SignInRequestDto(email));

        requested.StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);

        var session = await Verify(client, email, CodeFor(email));

        // The bearer header rather than the cookie the response also set, because the header is the
        // path a test can be sure about: HttpClient's cookie handling is a second thing that could
        // be what a failure is about.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);

        return client;
    }

    /// <summary>A client that identifies itself with the development header and nothing else.</summary>
    public HttpClient AsChosenPlayer(string id)
    {
        var client = CreateClient();

        client.DefaultRequestHeaders.Add("X-Player", id);

        return client;
    }

    /// <summary>
    /// Makes a code without sending anything — what <c>multisudoku accounts code</c> does, and the
    /// way somebody gets in when the provider has stopped accepting.
    /// </summary>
    public async Task<string> IssueCodeAsync(string email)
    {
        using var scope = Services.CreateScope();

        var issued = await scope.ServiceProvider.GetRequiredService<AuthService>().IssueCodeAsync(email);

        return issued.Code
            ?? throw new InvalidOperationException($"No code was made for {email}: {issued.Outcome}.");
    }

    /// <summary>The six digits the host sent to that address, from the most recent message.</summary>
    public string CodeFor(string email)
    {
        string body = Mail.Messages.LastOrDefault(m => m.To == email).Body
            ?? throw new InvalidOperationException($"Nothing was sent to {email}.");

        return Regex.Match(body, @"\d{6}").Value;
    }

    #endregion
    #region Private and protected members

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);

        // Its own store, and no import: the bundled corpora take minutes to read and no test here
        // is about a puzzle. What these tests need from the database is that it exists and can hold
        // a player.
        builder.UseSetting("Store:Path", _corpusPath);
        builder.UseSetting("Store:UserPath", _userPath);
        builder.UseSetting("Store:ImportWhenEmpty", "false");

        foreach ((string key, string? value) in _settings)
            builder.UseSetting(key, value);

        // Registered after the host's own choice, so this is what resolves. The host would otherwise
        // pick LoggingMailSender and the code would only be readable by parsing the log.
        builder.ConfigureTestServices(services => services.AddSingleton<IMailSender>(Mail));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing)
            return;

        // -wal and -shm as well: a SQLite file left half-checkpointed in the temp directory is
        // litter that looks like a database. The pool goes first, because a pooled connection keeps
        // the file open, and on Windows the delete then fails into the catch below. Without it every
        // run left all of its files behind.
        foreach (string path in new[] { _corpusPath, _userPath })
        {
            PuzzleDatabase.ReleaseConnections(path);

            foreach (string file in new[] { path, $"{path}-wal", $"{path}-shm" })
                try { File.Delete(file); } catch (IOException) { }
        }
    }

    private static async Task<SessionDto> Verify(HttpClient client, string email, string code)
    {
        var response = await client.PostAsJsonAsync("/api/auth/verify", new VerifyRequestDto(email, code));

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<SessionDto>()
            ?? throw new InvalidOperationException("Verifying returned no session.");
    }

    #endregion
}

/// <summary>Keeps what was sent instead of sending it, so a test can read the code back.</summary>
public class RecordingMailSender : IMailSender
{
    private readonly List<(string To, string Subject, string Body)> _messages = [];

    public IReadOnlyList<(string To, string Subject, string Body)> Messages
    {
        get { lock (_messages) return [.. _messages]; }
    }

    /// <summary>Whether the provider is refusing, the way a blocked key or a blocked IP refuses.</summary>
    public bool Refuses { get; set; }

    public Task SendAsync(
        string to, string subject, string body, CancellationToken cancellationToken = default)
    {
        if (Refuses)
            throw new HttpRequestException("403 Forbidden: the IP address is not authorised.");

        lock (_messages)
            _messages.Add((to, subject, body));

        return Task.CompletedTask;
    }
}
