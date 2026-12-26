namespace SudokuLib.Api.Host.Auth;

/// <summary>
/// Who the request turned out to be, once a gate has worked it out.
/// <para>
/// An endpoint asks for one by taking a <c>CurrentPlayer?</c> parameter and the framework binds it
/// from the context — there is no service to inject and nothing to remember to call. Nullable on
/// purpose even inside the player group: an Access service token gets through the admin gate
/// without being anybody, because a token is a machine and has no row here, and an endpoint that
/// needs a person should say so by refusing rather than by crashing.
/// </para>
/// </summary>
/// <param name="Id">The player row this request acts as.</param>
/// <param name="IsAdmin">
/// Whether that row may also use the admin surface. Never the whole answer on its own — the admin
/// gate checks this <i>and</i> a verified assertion — so it is here for endpoints that shade what
/// they return rather than for anything that decides access.
/// </param>
/// <param name="SessionId">
/// The device row this request arrived on, when it arrived on one. Null for an administrator behind
/// Access, who has no session here — which is why the endpoints that list and revoke devices are a
/// player concern and say so by needing this.
/// </param>
public record CurrentPlayer(string Id, bool IsAdmin, int? SessionId = null)
{
    #region Fields

    private const string _itemKey = "multisudoku.player";

    #endregion
    #region Public properties and methods

    /// <summary>
    /// How the framework binds a <c>CurrentPlayer?</c> parameter: out of the context, where the
    /// gate for this group put it. Nothing is resolved here — by the time an endpoint runs, the
    /// question has already been answered or the request has already been refused.
    /// </summary>
    public static ValueTask<CurrentPlayer?> BindAsync(HttpContext context) =>
        ValueTask.FromResult(Get(context));

    /// <summary>Who this request is, or null when nothing has decided.</summary>
    public static CurrentPlayer? Get(HttpContext context) =>
        context.Items.TryGetValue(_itemKey, out object? player) ? player as CurrentPlayer : null;

    /// <summary>Records who a gate decided this request is.</summary>
    public static void Set(HttpContext context, CurrentPlayer player) =>
        context.Items[_itemKey] = player;

    #endregion
}
