using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SudokuLib.Data;
using SudokuLib.Data.Entities;

namespace SudokuLib.Api.Services;

/// <summary>
/// Who may sign in, and what they are allowed to do.
/// <para>
/// Apart from <see cref="AuthService"/> on purpose. That class is the flow somebody goes through to
/// prove they are themselves, and its rules only make sense together; this one is the list of people
/// the flow is allowed to admit, edited by somebody else entirely. They share a table and nothing
/// else — which is why signing in reads <see cref="Player.Enabled"/> and never writes it, and this
/// writes it and never issues a session.
/// </para>
/// <para>
/// <b>Nothing here deletes anybody.</b> A player's solves are theirs and outlast their access, and
/// they are on leaderboards beside other people's. Somebody who leaves is disabled: they cannot sign
/// in, every device of theirs is signed out at once, and what they did is still true.
/// </para>
/// </summary>
public class AccountEditor(UserDbContext users, ILogger<AccountEditor> log)
{
    #region Public properties and methods

    /// <summary>
    /// Everybody, in the order players are offered in, with enough about each to recognise them.
    /// </summary>
    public async Task<IReadOnlyList<AccountDto>> GetAccountsAsync(
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        // counted in the query rather than by loading what is counted: an account row should not
        // cost a career of results to show
        var accounts = await users.Players
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new AccountDto(
                p.Id,
                p.Name,
                p.Email,
                p.IsAdmin,
                p.Enabled,
                p.InvitedAt,
                p.CreatedAt,
                p.Results.Count,
                p.Sessions.Count(s => s.RevokedAt == null && s.ExpiresAt > now)))
            .ToListAsync(cancellationToken);

        return accounts;
    }

    /// <summary>
    /// Adds somebody. With an address they can sign in; without one they are a household player of
    /// the kind an installation starts with.
    /// </summary>
    /// <exception cref="ArgumentException">The name is empty or too long, or the address could not be one.</exception>
    /// <exception cref="InvalidOperationException">Somebody already has that address.</exception>
    public async Task<AccountDto> CreateAsync(
        AccountRequestDto request, CancellationToken cancellationToken = default)
    {
        string name = RequireName(request.Name);
        string? address = request.Email is { Length: > 0 } ? RequireAddress(request.Email) : null;
        var now = DateTimeOffset.UtcNow;

        if (address is not null)
            await RequireAddressIsFreeAsync(address, takenBy: null, cancellationToken);

        var player = new Player
        {
            Id = await FreeIdAsync(name, cancellationToken),
            Name = name,
            Email = address,
            IsAdmin = request.IsAdmin,
            Enabled = true,
            InvitedAt = address is null ? null : now,

            // after the seeded ones, in the order they were added
            SortOrder = 900,
            CreatedAt = now
        };

        users.Players.Add(player);
        await users.SaveChangesAsync(cancellationToken);

        log.LogInformation("Added {Player} ({Email}), admin: {IsAdmin}.",
            player.Id, address ?? "no address", request.IsAdmin);

        return await DescribeAsync(player.Id, cancellationToken);
    }

    /// <summary>
    /// Changes somebody. Only the fields that are given are written.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such account.</exception>
    /// <exception cref="ArgumentException">The name is empty or too long, or the address could not be one.</exception>
    /// <exception cref="InvalidOperationException">
    /// Somebody else already has that address, or the change would leave the installation with
    /// nobody who can administer it.
    /// </exception>
    public async Task<AccountDto> UpdateAsync(
        string id, AccountUpdateDto request, CancellationToken cancellationToken = default)
    {
        var player = await users.Players.FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException($"There is no account '{id}'.");

        var now = DateTimeOffset.UtcNow;

        if (request.Name is not null)
            player.Name = RequireName(request.Name);

        if (request.Email is { Length: > 0 })
        {
            string address = RequireAddress(request.Email);

            if (address != player.Email)
            {
                await RequireAddressIsFreeAsync(address, takenBy: player.Id, cancellationToken);

                player.Email = address;

                // the date they were first given a way in, which a change of address does not move
                player.InvitedAt ??= now;
            }
        }

        // Checked before either is written, and against what the change would leave behind rather
        // than against what is there now. An installation with no way to administer it can only be
        // repaired by hand on the Pi.
        await RequireAnAdminSurvivesAsync(player, request, cancellationToken);

        if (request.IsAdmin is { } isAdmin)
            player.IsAdmin = isAdmin;

        if (request.Enabled is { } enabled && enabled != player.Enabled)
        {
            player.Enabled = enabled;

            if (!enabled)
            {
                // Within a request rather than within a year. Signing in again is what re-enabling
                // means, so there is nothing to restore: the sessions were the old permission.
                int signedOut = await RevokeEveryDeviceAsync(player.Id, now, cancellationToken);

                log.LogInformation("Disabled {Player} and signed out {Count} device(s).", player.Id, signedOut);
            }
        }

        await users.SaveChangesAsync(cancellationToken);

        return await DescribeAsync(player.Id, cancellationToken);
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// Refuses a change that would leave nobody able to administer the installation.
    /// <para>
    /// Only when there is somebody now: a store that has never had an admin is a store being set up,
    /// and refusing the first change to it would make it impossible to set one up at all.
    /// </para>
    /// </summary>
    private async Task RequireAnAdminSurvivesAsync(
        Player player, AccountUpdateDto request, CancellationToken cancellationToken)
    {
        bool losingAdmin = request.IsAdmin is false && player.IsAdmin;
        bool losingAccess = request.Enabled is false && player.Enabled;

        if (!losingAdmin && !losingAccess)
            return;

        if (!player.IsAdmin || !player.Enabled)
            return;

        int others = await users.Players.CountAsync(
            p => p.Id != player.Id && p.IsAdmin && p.Enabled, cancellationToken);

        if (others > 0)
            return;

        throw new InvalidOperationException(
            $"'{player.Id}' is the only administrator who can still sign in. Make somebody else an " +
            "administrator first, or this installation cannot be administered at all.");
    }

    private Task<int> RevokeEveryDeviceAsync(
        string playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        DateTimeOffset? revokedAt = now;

        return users.PlayerSessions
            .Where(s => s.PlayerId == playerId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, revokedAt), cancellationToken);
    }

    private static string RequireName(string? name)
    {
        string trimmed = (name ?? "").Trim();

        if (trimmed.Length == 0)
            throw new ArgumentException("An account needs a name.");

        if (trimmed.Length > PlayerLibrary.MaxNameLength)
            throw new ArgumentException(
                $"A name may be at most {PlayerLibrary.MaxNameLength} characters, and that one is {trimmed.Length}.");

        return trimmed;
    }

    private static string RequireAddress(string email) =>
        EmailAddresses.IsPlausible(email)
            ? EmailAddresses.Normalise(email)
            : throw new ArgumentException($"'{email}' is not an address a code could be sent to.");

    /// <summary>
    /// The check the unique index would make, made early so it is a sentence rather than a failed
    /// insert. The index is still what guarantees it.
    /// </summary>
    private async Task RequireAddressIsFreeAsync(
        string address, string? takenBy, CancellationToken cancellationToken)
    {
        var owner = await users.Players
            .Where(p => p.Email == address && p.Id != takenBy)
            .Select(p => p.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (owner is not null)
            throw new InvalidOperationException($"'{address}' is already {owner}'s address.");
    }

    /// <summary>
    /// A slug nobody has. Two people with the same name are two accounts, so the second gets a number
    /// rather than the first one's results.
    /// </summary>
    private async Task<string> FreeIdAsync(string name, CancellationToken cancellationToken)
    {
        string stem = Slugs.From(name);

        if (stem.Length == 0)
            stem = "player";

        var taken = await users.Players
            .Where(p => p.Id == stem || p.Id.StartsWith(stem + "-"))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        if (!taken.Contains(stem))
            return stem;

        for (int suffix = 2; ; suffix++)
        {
            string candidate = $"{stem}-{suffix}";

            if (!taken.Contains(candidate))
                return candidate;
        }
    }

    /// <summary>Reads the row back the way a listing shows it, so a write answers in the shape a screen holds.</summary>
    private async Task<AccountDto> DescribeAsync(string id, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        return await users.Players
            .Where(p => p.Id == id)
            .Select(p => new AccountDto(
                p.Id,
                p.Name,
                p.Email,
                p.IsAdmin,
                p.Enabled,
                p.InvitedAt,
                p.CreatedAt,
                p.Results.Count,
                p.Sessions.Count(s => s.RevokedAt == null && s.ExpiresAt > now)))
            .FirstAsync(cancellationToken);
    }

    #endregion
}
