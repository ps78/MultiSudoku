namespace SudokuLib.Api.Host.Auth;

/// <summary>
/// What this installation accepts as proof, read once on the way up.
/// <para>
/// Two bypasses live here, and they are the dangerous part of the whole feature: each one turns a
/// gate into a formality. Neither is a switch somebody can be trusted to remember, so
/// <see cref="Validate"/> refuses to let the host start when one is set outside development, and
/// the host says on its first line which of them are on.
/// </para>
/// </summary>
/// <param name="AccessTeam">
/// The Cloudflare Zero Trust team name — the <c>&lt;team&gt;</c> of
/// <c>https://&lt;team&gt;.cloudflareaccess.com</c>. Null when this installation has no Access in
/// front of it, which is every installation that is not the deployment.
/// </param>
/// <param name="AccessAudience">
/// The Access application's AUD tag. Checking it is what stops an assertion minted for somebody
/// else's application in the same team from working here, so it is required alongside the team
/// rather than optional beside it.
/// </param>
/// <param name="ServiceTokens">
/// Access service token client ids that count as an administrator. A service token carries no
/// address — Cloudflare puts its client id in <c>common_name</c> instead of an <c>email</c> — so
/// there is no player row to check it against and the allowlist has to be configuration. Empty by
/// default: a browser is the normal way in.
/// </param>
/// <param name="AdminBypass">
/// Treat every request to the admin surface as an administrator. The one setting in this repository
/// that turns the whole plan off, and it exists so that a development machine needs no Cloudflare.
/// </param>
/// <param name="PlayerBypass">
/// Open the player surface, and accept <c>X-Player</c> as the identity on it. This is what lets
/// <c>run_player_local.ps1</c> be something you can run without a mail provider: it is the old
/// "choose a player from a list" behaviour, kept for the machine it was designed for. A request with
/// no header is still let through as nobody, because choosing from the list means reading it first;
/// being nobody reads and does not record a solve.
/// </param>
public record AuthOptions(
    string? AccessTeam,
    string? AccessAudience,
    IReadOnlyList<string> ServiceTokens,
    bool AdminBypass,
    bool PlayerBypass)
{
    #region Public properties and methods

    /// <summary>Whether an Access assertion can be verified at all.</summary>
    public bool AccessConfigured =>
        AccessTeam is { Length: > 0 } && AccessAudience is { Length: > 0 };

    /// <summary>Who signs an assertion this installation will believe.</summary>
    public string Issuer => $"https://{AccessTeam}.cloudflareaccess.com";

    /// <summary>Where the keys that signature is checked against are published.</summary>
    public Uri CertificateUri => new($"{Issuer}/cdn-cgi/access/certs");

    /// <summary>
    /// Reads the settings out of configuration. Everything is absent by default, so a host started
    /// with no configuration at all has no bypass and no Access — which is the shape that refuses
    /// everybody rather than the shape that admits them.
    /// </summary>
    public static AuthOptions Read(IConfiguration configuration) => new(
        configuration["Auth:Access:Team"],
        configuration["Auth:Access:Audience"],
        [.. (configuration.GetSection("Auth:Access:ServiceTokens").Get<string[]>() ?? [])
            .Where(token => !string.IsNullOrWhiteSpace(token))],
        configuration.GetValue("Auth:AdminBypass", false),
        configuration.GetValue("Auth:PlayerBypass", false));

    /// <summary>
    /// Refuses to start on a combination that would be open without meaning to be.
    /// <para>
    /// The condition is the environment rather than the binding, which is the correction this made
    /// to the plan it came from. A binding cannot tell the two cases apart: the deployment publishes
    /// to <c>127.0.0.1</c> because <c>cloudflared</c> dials it there, so "bound to loopback" is true
    /// of production and would have let both bypasses through in the one place they must never be.
    /// Inside the container Kestrel binds <c>0.0.0.0</c> regardless, so the test could not even see
    /// the published address. The environment is set by the compose file, is visible in
    /// <c>docker inspect</c>, and means what it says.
    /// </para>
    /// </summary>
    /// <exception cref="InvalidOperationException">A bypass is on outside development.</exception>
    public void Validate(IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
            return;

        List<string> refused = [];

        if (AdminBypass)
            refused.Add("Auth:AdminBypass admits anybody to every destructive endpoint there is");

        if (PlayerBypass)
            refused.Add("Auth:PlayerBypass lets a caller be whoever the X-Player header says");

        if (refused.Count == 0)
            return;

        throw new InvalidOperationException(
            $"Refusing to start in the {environment.EnvironmentName} environment: " +
            string.Join("; ", refused) + ". Both are development conveniences and neither has a " +
            "safe use anywhere else. Unset them, or set ASPNETCORE_ENVIRONMENT=Development if this " +
            "really is a development machine.");
    }

    #endregion
}
