using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace SudokuLib.Api.Host.Tests;

/// <summary>
/// The pieces of the admin gate that can be checked without Cloudflare in the room.
/// <para>
/// Verifying a real assertion needs a real signature from a real team, so what is left to pin here
/// is the part that would break silently: whether the document Cloudflare publishes its keys in can
/// be read at all, and where an assertion is looked for. Both were verified once against the live
/// endpoint; this is what keeps them true.
/// </para>
/// </summary>
public class TestAccessVerifier
{
    #region The key document

    /// <summary>
    /// Cloudflare does not publish a bare JWKS. Alongside <c>keys</c> it sends <c>public_cert</c>
    /// and <c>public_certs</c>, which are the same keys again in PEM form for people not using a
    /// JWKS library at all.
    /// <para>
    /// <see cref="JsonWebKeySet"/> puts unknown members in <c>AdditionalData</c> and carries on,
    /// which is the only reason this works. That is a property of the library rather than a promise
    /// in a specification, so it is worth a test: if a future version rejected the extra members
    /// instead, every administrator would be locked out at once and the message would be about
    /// signing keys rather than about a document shape.
    /// </para>
    /// </summary>
    [Fact]
    public void TestTheKeyDocumentCloudflarePublishesCanBeRead()
    {
        var keys = new JsonWebKeySet(CloudflareShapedKeys());

        keys.Keys.Should().HaveCount(2, "Cloudflare publishes the current key and the next one");
        keys.GetSigningKeys().Should().HaveCount(2);
        keys.AdditionalData.Keys.Should().Contain(["public_cert", "public_certs"]);
    }

    #endregion
    #region Where an assertion is looked for

    [Fact]
    public void TestTheHeaderIsRead()
    {
        var request = new DefaultHttpContext().Request;

        request.Headers[AccessVerifier.HeaderName] = "from-the-header";

        AccessVerifier.ReadAssertion(request).Should().Be("from-the-header");
    }

    /// <summary>
    /// The cookie is the path that matters for an api call made by a page behind Access: the request
    /// did not itself pass through an Access application, so nothing put a header on it, but the
    /// browser sends the cookie to every path on the host.
    /// </summary>
    [Fact]
    public void TestTheCookieIsReadWhenThereIsNoHeader()
    {
        var request = new DefaultHttpContext().Request;

        request.Headers.Cookie = $"{AccessVerifier.CookieName}=from-the-cookie";

        AccessVerifier.ReadAssertion(request).Should().Be("from-the-cookie");
    }

    /// <summary>
    /// The header wins, for the same reason it does for a session token: a tool pointed at this host
    /// explicitly should not be answered as whoever the browser happens to be signed in as.
    /// </summary>
    [Fact]
    public void TestTheHeaderWins()
    {
        var request = new DefaultHttpContext().Request;

        request.Headers[AccessVerifier.HeaderName] = "from-the-header";
        request.Headers.Cookie = $"{AccessVerifier.CookieName}=from-the-cookie";

        AccessVerifier.ReadAssertion(request).Should().Be("from-the-header");
    }

    [Fact]
    public void TestARequestCarryingNeitherProvesNothing()
    {
        AccessVerifier.ReadAssertion(new DefaultHttpContext().Request).Should().BeNull();
    }

    #endregion
    #region Configuration

    /// <summary>
    /// An unset service token is no service token.
    /// <para>
    /// The compose file sets <c>Auth__Access__ServiceTokens__0</c> unconditionally, so an
    /// installation that has never made one configures an empty string rather than nothing at all.
    /// Left alone that is a one-element allowlist containing <c>""</c>, which is a list this host
    /// would then say it accepts one token for — a thing the startup log reports and nobody could
    /// make sense of.
    /// </para>
    /// </summary>
    [Fact]
    public void TestAnEmptyServiceTokenIsNotAToken()
    {
        Options(new() { ["Auth:Access:ServiceTokens:0"] = "" })
            .ServiceTokens.Should().BeEmpty();
    }

    [Fact]
    public void TestAConfiguredServiceTokenIsRead()
    {
        Options(new() { ["Auth:Access:ServiceTokens:0"] = "abc123.access" })
            .ServiceTokens.Should().ContainSingle().Which.Should().Be("abc123.access");
    }

    private static AuthOptions Options(Dictionary<string, string?> settings) =>
        AuthOptions.Read(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

    #endregion
    #region Private and protected members

    /// <summary>
    /// A key document shaped the way Cloudflare's is, built from throwaway keys. Synthesised rather
    /// than captured so that the test names one installation's keys nowhere and cannot expire.
    /// </summary>
    private static string CloudflareShapedKeys()
    {
        var keys = Enumerable.Range(0, 2).Select(index =>
        {
            using var rsa = RSA.Create(2048);

            var parameters = rsa.ExportParameters(false);

            return new Dictionary<string, object>
            {
                ["kid"] = $"{index:x32}",
                ["kty"] = "RSA",
                ["alg"] = "RS256",
                ["use"] = "sig",
                ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
                ["n"] = Base64UrlEncoder.Encode(parameters.Modulus)
            };
        }).ToArray();

        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["keys"] = keys,

            // The members that are not part of a JWKS, and the whole point of this fixture.
            ["public_cert"] = new Dictionary<string, string>
            {
                ["kid"] = keys[0]["kid"].ToString()!,
                ["cert"] = "-----BEGIN CERTIFICATE-----\nnot a real one\n-----END CERTIFICATE-----\n"
            },
            ["public_certs"] = new[]
            {
                new Dictionary<string, string>
                {
                    ["kid"] = keys[0]["kid"].ToString()!,
                    ["cert"] = "-----BEGIN CERTIFICATE-----\nnot a real one\n-----END CERTIFICATE-----\n"
                }
            }
        });
    }

    #endregion
}
