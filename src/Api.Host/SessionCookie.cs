namespace SudokuLib.Api.Host;

/// <summary>
/// How a session token travels, and how a device gets its name.
/// <para>
/// Two ways in, one way out. A browser gets a cookie it cannot read — the token never touches
/// JavaScript, so a cross-site scripting bug in the app cannot carry it away — and anything that is
/// not a browser sends an <c>Authorization: Bearer</c> header instead. The header path costs three
/// lines and is what makes a native client later a change to a client rather than to this host.
/// </para>
/// </summary>
public static class SessionCookie
{
    #region Fields

    /// <summary>
    /// What the cookie is called. Prefixed so it reads as this application's in a browser's list of
    /// everything the domain has stored.
    /// </summary>
    public const string Name = "multisudoku_session";

    #endregion
    #region Public properties and methods

    /// <summary>
    /// The token this request carries, from the header if it has one and the cookie otherwise, or
    /// null when it carries none.
    /// <para>
    /// The header wins so that a tool being pointed at the host explicitly is not quietly answered
    /// as whoever the browser happened to be signed in as.
    /// </para>
    /// </summary>
    public static string? Read(HttpRequest request)
    {
        string? authorization = request.Headers.Authorization;

        if (authorization is { Length: > 7 } &&
            authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return authorization[7..].Trim();

        return request.Cookies.TryGetValue(Name, out string? cookie) && cookie.Length > 0
            ? cookie
            : null;
    }

    /// <summary>Puts the token in a cookie that lasts as long as the session does.</summary>
    public static void Write(HttpContext context, string token, DateTimeOffset expiresAt) =>
        context.Response.Cookies.Append(Name, token, new CookieOptions
        {
            HttpOnly = true,

            // Over https always, which in the deployment is always. Not over plain http, because
            // Safari refuses a Secure cookie even from localhost and a developer would be left with
            // a sign-in that appears to succeed and then forgets them.
            Secure = context.Request.IsHttps,

            // Lax rather than Strict: following a link to a puzzle from a message should arrive
            // signed in. The api is same-origin with the app it serves, so nothing here needs None.
            SameSite = SameSiteMode.Lax,
            Expires = expiresAt,
            Path = "/",
            IsEssential = true
        });

    /// <summary>Takes the cookie away. Paired with revoking the row; neither is enough alone.</summary>
    public static void Clear(HttpContext context) =>
        context.Response.Cookies.Append(Name, "", new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UnixEpoch,
            Path = "/",
            IsEssential = true
        });

    /// <summary>
    /// A rough name for the device signing in, from its user agent — "Windows, Firefox".
    /// <para>
    /// A guess, and only ever shown back to the person it belongs to so they can tell which row is
    /// the tablet. Nothing is decided on it: a client sends whatever it likes here.
    /// </para>
    /// </summary>
    public static string? DescribeDevice(HttpRequest request)
    {
        string agent = request.Headers.UserAgent.ToString();

        if (agent.Length == 0)
            return null;

        string? platform =
            agent.Contains("iPhone") ? "iPhone"
            : agent.Contains("iPad") ? "iPad"
            : agent.Contains("Android") ? "Android"
            : agent.Contains("Windows") ? "Windows"
            : agent.Contains("Mac OS X") ? "Mac"
            : agent.Contains("Linux") ? "Linux"
            : null;

        // order matters: every one of these says it is Safari, and most also say Chrome
        string? browser =
            agent.Contains("Edg/") ? "Edge"
            : agent.Contains("OPR/") ? "Opera"
            : agent.Contains("Firefox/") ? "Firefox"
            : agent.Contains("Chrome/") ? "Chrome"
            : agent.Contains("Safari/") ? "Safari"
            : null;

        string described = string.Join(", ", new[] { platform, browser }.Where(part => part is not null));

        return described.Length == 0 ? null : described;
    }

    #endregion
}
