using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace SudokuLib.Api.Host.Auth;

/// <summary>
/// Who Cloudflare Access says is asking — checked here rather than taken on trust.
/// <para>
/// Access puts a signed assertion on every request that gets through it. The temptation is to read
/// the header and believe it, and that is wrong for a reason that has nothing to do with Cloudflare:
/// the header is just a header. Anything that can reach the container directly can set one, and on
/// a LAN that is every device in the house. So the signature is checked against the team's published
/// keys, the audience against this application's own tag, and the expiry against the clock. A forged
/// header then proves nothing, and a real assertion minted for a different application in the same
/// team proves nothing either.
/// </para>
/// </summary>
public class AccessVerifier(AuthOptions options, IHttpClientFactory clients, ILogger<AccessVerifier> log)
{
    #region Fields

    /// <summary>The header Access puts on a request it has let through.</summary>
    public const string HeaderName = "Cf-Access-Jwt-Assertion";

    /// <summary>
    /// The cookie carrying the same assertion. A browser sends it to every path on the host, which
    /// is what lets an api call made by a page behind Access be recognised even though the call
    /// itself did not pass through an Access application.
    /// </summary>
    public const string CookieName = "CF_Authorization";

    /// <summary>
    /// How long a fetched key set is used before it is fetched again. Cloudflare publishes a new key
    /// well before it signs with it, so this is short enough that a rotation is never noticed and
    /// long enough that the key endpoint is not a dependency of every request.
    /// </summary>
    private static readonly TimeSpan _refreshInterval = TimeSpan.FromHours(12);

    /// <summary>
    /// The soonest an unrecognised signature may cause an unscheduled fetch. Without a floor, a
    /// stream of junk tokens is a stream of outbound requests, and this host would be doing the
    /// hammering on somebody else's behalf.
    /// </summary>
    private static readonly TimeSpan _minimumRefreshInterval = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonWebTokenHandler _handler = new();

    private JsonWebKeySet? _keys;
    private DateTimeOffset _fetchedAt = DateTimeOffset.MinValue;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// The identity this request proves, or null when it proves none.
    /// <para>
    /// Null covers every failure on purpose — no assertion, a bad signature, the wrong audience, an
    /// expired token — because the caller does the same thing with all of them, and telling them
    /// apart over the wire only helps somebody working out what to forge. The log tells them apart.
    /// </para>
    /// </summary>
    public async Task<AccessIdentity?> VerifyAsync(
        HttpRequest request, CancellationToken cancellationToken = default)
    {
        if (!options.AccessConfigured)
            return null;

        string? token = ReadAssertion(request);

        if (token is null)
            return null;

        var result = await ValidateAsync(token, cancellationToken);

        if (result is null || !result.IsValid)
        {
            log.LogWarning("An Access assertion was rejected: {Reason}{Hint}",
                result?.Exception?.Message ?? "no signing keys could be fetched",
                Misconfiguration(token, result));

            return null;
        }

        // An assertion for a person carries the address they signed in with; one for a service token
        // carries the token's client id instead, because there is nobody to have an address.
        if (Claim(result, "email") is { Length: > 0 } email)
            return new AccessIdentity(email, null);

        if (Claim(result, "common_name") is { Length: > 0 } commonName)
            return new AccessIdentity(null, commonName);

        log.LogWarning("An Access assertion verified but carried neither an email nor a common_name.");

        return null;
    }

    /// <summary>
    /// The assertion this request carries: the header first, then the cookie.
    /// <para>
    /// The header wins for the same reason it does for a session token — a tool pointed at the host
    /// explicitly should not be answered as whoever the browser happens to be.
    /// </para>
    /// </summary>
    public static string? ReadAssertion(HttpRequest request)
    {
        if (request.Headers.TryGetValue(HeaderName, out var header) &&
            header.ToString() is { Length: > 0 } assertion)
            return assertion;

        return request.Cookies.TryGetValue(CookieName, out string? cookie) && cookie.Length > 0
            ? cookie
            : null;
    }

    #endregion
    #region Private and protected members

    private static string? Claim(TokenValidationResult result, string name) =>
        result.Claims.TryGetValue(name, out object? value) ? value as string : null;

    /// <summary>
    /// What the assertion said about itself, when the reason it was rejected is one that a person
    /// has almost certainly caused by typing the wrong thing into configuration.
    /// <para>
    /// Both of these failures are silent and identical from outside — a 403 — and both have exactly
    /// one cause worth checking. Reading the claims back is safe here and only here: an audience or
    /// issuer rejection happens <i>after</i> the signature has been checked, so what is being quoted
    /// is a token Cloudflare really did sign. Nothing is decided on it; it goes to the log so that
    /// the answer is in the same place as the complaint.
    /// </para>
    /// </summary>
    private string Misconfiguration(string token, TokenValidationResult? result)
    {
        try
        {
            return result?.Exception switch
            {
                SecurityTokenInvalidAudienceException =>
                    $" — it was minted for audience '{string.Join("', '", new JsonWebToken(token).Audiences)}' " +
                    $"and this host is configured for '{options.AccessAudience}'. Auth:Access:Audience " +
                    "is the Application Audience (AUD) Tag of the Access application in front of it.",

                SecurityTokenInvalidIssuerException =>
                    $" — it was issued by '{new JsonWebToken(token).Issuer}' and this host is " +
                    $"configured for '{options.Issuer}'. Auth:Access:Team is the team name alone, " +
                    "not the whole team domain.",

                _ => ""
            };
        }
        catch (ArgumentException)
        {
            // Unreadable enough that it could not be parsed a second time. The message above already
            // says what was wrong with it, and a diagnostic must not be the thing that throws.
            return "";
        }
    }

    /// <summary>
    /// Checks one assertion, fetching the keys if they are missing or stale.
    /// <para>
    /// A failure retries once against freshly fetched keys, which is how a rotation that happened
    /// between two requests is survived rather than reported as a bad signature for twelve hours.
    /// <see cref="_minimumRefreshInterval"/> is what stops that becoming a way to make this host
    /// call Cloudflare on demand.
    /// </para>
    /// </summary>
    private async Task<TokenValidationResult?> ValidateAsync(
        string token, CancellationToken cancellationToken)
    {
        var keys = await GetKeysAsync(force: false, cancellationToken);

        if (keys is null)
            return null;

        var result = await _handler.ValidateTokenAsync(token, Parameters(keys));

        if (result.IsValid)
            return result;

        // Only a signature nobody can check is worth a second fetch. A wrong audience or an expired
        // token is a settled answer, and fetching again would not change it.
        if (result.Exception is not SecurityTokenSignatureKeyNotFoundException and
            not SecurityTokenInvalidSignatureException)
            return result;

        if (DateTimeOffset.UtcNow - _fetchedAt < _minimumRefreshInterval)
            return result;

        keys = await GetKeysAsync(force: true, cancellationToken);

        return keys is null ? result : await _handler.ValidateTokenAsync(token, Parameters(keys));
    }

    private TokenValidationParameters Parameters(JsonWebKeySet keys) => new()
    {
        ValidIssuer = options.Issuer,
        ValidAudience = options.AccessAudience,
        IssuerSigningKeys = keys.GetSigningKeys(),

        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,

        // The Pi and Cloudflare both keep time over ntp; a minute covers the drift between them
        // without widening the window an expired assertion still works in to anything that matters.
        ClockSkew = TimeSpan.FromMinutes(1)
    };

    private async Task<JsonWebKeySet?> GetKeysAsync(bool force, CancellationToken cancellationToken)
    {
        if (!force && Fresh())
            return _keys;

        await _gate.WaitAsync(cancellationToken);

        try
        {
            // Somebody else may have fetched while this call waited for the gate, which is the
            // common case when a restarted host takes its first few requests at once.
            if (!force && Fresh())
                return _keys;

            string json = await clients.CreateClient(nameof(AccessVerifier))
                .GetStringAsync(options.CertificateUri, cancellationToken);

            _keys = new JsonWebKeySet(json);
            _fetchedAt = DateTimeOffset.UtcNow;

            log.LogInformation("Fetched {Count} Access signing keys from {Uri}.",
                _keys.Keys.Count, options.CertificateUri);

            return _keys;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            log.LogError(exception, "Could not fetch the Access signing keys from {Uri}. " +
                                    "The admin surface refuses everybody until this succeeds.",
                options.CertificateUri);

            // The stale set rather than nothing: keys that are twelve hours old still verify every
            // assertion signed with them, and a Cloudflare outage should not also be an outage here.
            return _keys;
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool Fresh() =>
        _keys is not null && DateTimeOffset.UtcNow - _fetchedAt < _refreshInterval;

    #endregion
}

/// <summary>
/// Who an assertion was minted for: a person, by address, or a service token, by client id. Exactly
/// one of the two is ever set.
/// </summary>
public record AccessIdentity(string? Email, string? ServiceToken);
