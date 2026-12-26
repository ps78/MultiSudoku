using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Services;

/// <summary>
/// Who counts whom as a friend, and therefore who may see whose solves.
/// <para>
/// <b>A solve is visible to its player and to their friends, and to nobody else.</b> That is the
/// whole of the rule, and <see cref="CanSeeAsync"/> and <see cref="CircleOfAsync"/> are the only two
/// ways it is asked: the results endpoint asks the first, the leaderboard filters by the second. A
/// friendship is mutual by construction — one row for the pair, accepted by the one who did not ask
/// — so there is no "I can see yours but you cannot see mine".
/// </para>
/// <para>
/// Every write here is first-person: the endpoint passes the signed-in player as
/// <c>playerId</c>, and what it changes is that player's side of a row. Asking somebody who has
/// already asked you is an acceptance rather than a second request, and saying no in any form —
/// refusing, withdrawing, ending it — deletes the row, so the two people are back where they were
/// before anybody asked.
/// </para>
/// <para>
/// Only the user store: nothing about a friendship is in the corpus, so this, unlike
/// <see cref="PlayerLibrary"/>, does not cross between the two files.
/// </para>
/// </summary>
public class FriendLibrary(UserDbContext users)
{
    #region Fields

    /// <summary>How many people a search offers at most. A list longer than a screen is a list nobody reads.</summary>
    public const int MaxMatches = 20;

    /// <summary>
    /// The shortest name fragment a search acts on. One letter matches most of any roster, which is
    /// a roster rather than a search.
    /// </summary>
    public const int MinQueryLength = 2;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Whether <paramref name="viewerId"/> may see what <paramref name="playerId"/> has solved:
    /// they are the same person, or friends.
    /// </summary>
    public async Task<bool> CanSeeAsync(
        string viewerId,
        string playerId,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(viewerId, playerId, StringComparison.Ordinal))
            return true;

        var (a, b) = Friendship.Pair(viewerId, playerId);

        return await users.Friendships.AnyAsync(
            f => f.PlayerA == a && f.PlayerB == b && f.AcceptedAt != null, cancellationToken);
    }

    /// <summary>
    /// The player and everybody they are friends with: whose solves they may see.
    /// </summary>
    public async Task<IReadOnlySet<string>> CircleOfAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        var rows = await users.Friendships
            .Where(f => (f.PlayerA == playerId || f.PlayerB == playerId) && f.AcceptedAt != null)
            .ToListAsync(cancellationToken);

        var circle = rows.Select(f => f.Other(playerId)).ToHashSet(StringComparer.Ordinal);
        circle.Add(playerId);

        return circle;
    }

    /// <summary>
    /// Everybody this player is connected to: friends, requests waiting for their answer, and
    /// requests of theirs nobody has answered yet.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such player.</exception>
    public async Task<FriendsDto> GetFriendsAsync(
        string playerId,
        CancellationToken cancellationToken = default)
    {
        await RequirePlayerAsync(playerId, cancellationToken);

        var rows = await users.Friendships
            .Where(f => f.PlayerA == playerId || f.PlayerB == playerId)
            .ToListAsync(cancellationToken);

        var others = rows.Select(f => f.Other(playerId)).ToList();

        // counted in the query, like the roster: a friend with a thousand solves is one number
        var people = await users.Players
            .Where(p => others.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.Enabled, Solved = p.Results.Count })
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        List<FriendDto> friends = [];
        List<PendingFriendDto> incoming = [];
        List<PendingFriendDto> outgoing = [];

        foreach (var row in rows)
        {
            // Somebody switched off is left out rather than shown: they cannot answer a request,
            // and a friend nobody can reach is a row that does nothing. Their row stays, so being
            // let back in restores the friendship rather than asking for it again.
            if (!people.TryGetValue(row.Other(playerId), out var other) || !other.Enabled)
                continue;

            if (row.AcceptedAt is { } since)
                friends.Add(new FriendDto(other.Id, other.Name, other.Solved, since));
            else if (row.RequestedBy == playerId)
                outgoing.Add(new PendingFriendDto(other.Id, other.Name, row.RequestedAt));
            else
                incoming.Add(new PendingFriendDto(other.Id, other.Name, row.RequestedAt));
        }

        // Ordered here rather than in the query: the requests by date, and SQLite cannot order a
        // DateTimeOffset — the column is an integer, but the property is not.
        return new FriendsDto(
            [.. friends.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)],
            [.. incoming.OrderByDescending(f => f.RequestedAt)],
            [.. outgoing.OrderByDescending(f => f.RequestedAt)]);
    }

    /// <summary>
    /// The people a player could be looking for, by part of a name or by a whole address, with where
    /// each of them stands with the player asking.
    /// <para>
    /// <b>An address matches only whole.</b> A name is something somebody playing here already
    /// shows to everybody they play with; an address is not. Matching part of one would make this a
    /// way to read the addresses of everybody here a letter at a time, so a query with an <c>@</c>
    /// in it finds the one player with exactly that address and nobody else — and the result shows
    /// the name, never the address.
    /// </para>
    /// <para>
    /// Never the player asking, and never somebody who has been switched off.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<PlayerRelationDto>> SearchAsync(
        string playerId,
        string? query,
        CancellationToken cancellationToken = default)
    {
        string needle = (query ?? "").Trim();

        var candidates = users.Players.Where(p => p.Id != playerId && p.Enabled);

        if (needle.Contains('@'))
        {
            if (!EmailAddresses.IsPlausible(needle))
                return [];

            string email = EmailAddresses.Normalise(needle);
            candidates = candidates.Where(p => p.Email == email);
        }
        else
        {
            if (needle.Length < MinQueryLength)
                return [];

            // lower() on both sides rather than LIKE, which would need its wildcards escaped. SQLite
            // lowercases ASCII only; a name in another script still matches as typed.
            string lowered = needle.ToLowerInvariant();
            candidates = candidates.Where(p => p.Name.ToLower().Contains(lowered));
        }

        var found = await candidates
            .OrderBy(p => p.Name)
            .Take(MaxMatches)
            .Select(p => new { p.Id, p.Name })
            .ToListAsync(cancellationToken);

        if (found.Count == 0)
            return [];

        var relations = await RelationsAsync(playerId, cancellationToken);

        return [.. found.Select(p => new PlayerRelationDto(
            p.Id, p.Name, relations.GetValueOrDefault(p.Id, FriendRelation.None)))];
    }

    /// <summary>
    /// Asks to be friends with somebody — or, when they have already asked, says yes.
    /// <para>
    /// Idempotent, which is why the endpoint is a PUT: asking again while a request is waiting, or
    /// asking a friend, changes nothing and answers with where things stand.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">Asking yourself.</exception>
    /// <exception cref="KeyNotFoundException">Either player is not there, or the other cannot sign in.</exception>
    public async Task<PlayerRelationDto> RequestAsync(
        string playerId,
        string otherId,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(playerId, otherId, StringComparison.Ordinal))
            throw new ArgumentException("You cannot be your own friend here — you can already see your own solves.");

        await RequirePlayerAsync(playerId, cancellationToken);

        var other = await users.Players
            .Where(p => p.Id == otherId && p.Enabled)
            .Select(p => new { p.Id, p.Name })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException($"No player '{otherId}'.");

        var (a, b) = Friendship.Pair(playerId, otherId);
        var row = await users.Friendships.FindAsync([a, b], cancellationToken);
        var now = DateTimeOffset.UtcNow;

        if (row is null)
        {
            users.Friendships.Add(new Friendship
            {
                PlayerA = a,
                PlayerB = b,
                RequestedBy = playerId,
                RequestedAt = now
            });
        }
        else if (row.AcceptedAt is null && row.RequestedBy != playerId)
        {
            // they asked first, so asking back is the answer they were waiting for
            row.AcceptedAt = now;
        }

        await users.SaveChangesAsync(cancellationToken);

        row ??= await users.Friendships.FindAsync([a, b], cancellationToken);

        return new PlayerRelationDto(other.Id, other.Name, RelationOf(row!, playerId));
    }

    /// <summary>
    /// Undoes whatever there is between two players: refuses a request, withdraws one, or ends a
    /// friendship. Nothing there is not an error — the answer to "make sure we are not connected"
    /// is the same either way.
    /// </summary>
    public async Task RemoveAsync(
        string playerId,
        string otherId,
        CancellationToken cancellationToken = default)
    {
        var (a, b) = Friendship.Pair(playerId, otherId);

        if (await users.Friendships.FindAsync([a, b], cancellationToken) is not { } row)
            return;

        users.Friendships.Remove(row);
        await users.SaveChangesAsync(cancellationToken);
    }

    #endregion
    #region Private and protected members

    private static string RelationOf(Friendship row, string playerId) =>
        row.AcceptedAt is not null ? FriendRelation.Friend
        : row.RequestedBy == playerId ? FriendRelation.Outgoing
        : FriendRelation.Incoming;

    /// <summary>Where this player stands with everybody they have a row with, by the other's id.</summary>
    private async Task<Dictionary<string, string>> RelationsAsync(
        string playerId,
        CancellationToken cancellationToken)
    {
        var rows = await users.Friendships
            .Where(f => f.PlayerA == playerId || f.PlayerB == playerId)
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(f => f.Other(playerId), f => RelationOf(f, playerId), StringComparer.Ordinal);
    }

    private async Task RequirePlayerAsync(string playerId, CancellationToken cancellationToken)
    {
        if (!await users.Players.AnyAsync(p => p.Id == playerId, cancellationToken))
            throw new KeyNotFoundException($"No player '{playerId}'.");
    }

    #endregion
}
