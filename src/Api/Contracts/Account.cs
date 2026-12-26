namespace SudokuLib.Api.Contracts;

/// <summary>
/// A player seen from the other side: not what they have solved, but whether they may sign in and
/// what they are allowed to do.
/// <para>
/// The same row as <see cref="PlayerDto"/>. Two views because they answer to different people — the
/// player app asks who plays here and shows a name, and this one is the administration screen,
/// where an address and an admin flag are the whole point.
/// </para>
/// </summary>
/// <param name="Email">What they sign in with, or null for a row nobody has given an address.</param>
/// <param name="Enabled">Whether they may sign in at all.</param>
/// <param name="InvitedAt">When they were first given an address. Null for a row that never has been.</param>
/// <param name="Solved">How many puzzles they have solved. Shown so that a row is recognisable as a person.</param>
/// <param name="Devices">How many devices they are currently signed in on.</param>
public record AccountDto(
    string Id,
    string Name,
    string? Email,
    bool IsAdmin,
    bool Enabled,
    DateTimeOffset? InvitedAt,
    DateTimeOffset CreatedAt,
    int Solved,
    int Devices);

/// <summary>
/// Adding somebody.
/// </summary>
/// <param name="Email">
/// Optional. With one they can sign in; without one this is a household player of the kind an
/// installation starts with, who is chosen from a list and has no way in from outside.
/// </param>
public record AccountRequestDto(string Name, string? Email = null, bool IsAdmin = false);

/// <summary>
/// Changing somebody. Every field is optional and only what is given is written, so a screen that
/// edits one thing sends one thing.
/// </summary>
/// <param name="Email">
/// A new address, or the first one. It cannot be taken away again: an account with no address is one
/// nobody can sign in to, which is what <see cref="Enabled"/> is for and says so much more clearly.
/// </param>
/// <param name="Enabled">
/// Turning this off signs every one of their devices out immediately. Turning it back on does not
/// sign them back in — they sign in again, which is the only way that could work.
/// </param>
public record AccountUpdateDto(
    string? Name = null,
    string? Email = null,
    bool? IsAdmin = null,
    bool? Enabled = null);
