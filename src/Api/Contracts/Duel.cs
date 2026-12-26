namespace SudokuLib.Api.Contracts;

/// <summary>
/// Challenging a friend to race on one puzzle.
/// </summary>
/// <param name="PuzzleId">The puzzle's public id. Neither of the two may have solved or started it.</param>
/// <param name="FriendId">Who to challenge. Has to be a friend — an accepted one.</param>
/// <param name="Name">What the app calls the puzzle, so both players' screens say the same thing.</param>
public record DuelChallengeRequestDto(string PuzzleId, string FriendId, string? Name = null);

/// <summary>One of the two in a duel, and how far they have got.</summary>
/// <param name="Filled">How many of the cells the clues leave empty they have filled, right or wrong.</param>
public record DuelPlayerDto(string Id, string Name, int Filled);

/// <summary>
/// A duel, whole: everything a screen needs to draw the race, sent with every change.
/// </summary>
/// <param name="State">
/// <c>invited</c> until the opponent says yes; <c>countdown</c> from then until the start;
/// <c>playing</c> until it is decided; <c>over</c> once it has been — won, forfeited, declined,
/// withdrawn or called off.
/// </param>
/// <param name="Blanks">How many cells the clues leave empty — what a full progress bar is.</param>
/// <param name="StartsInMs">
/// How long until the race starts, as of the moment this was sent: negative once it has, by how long
/// ago. Relative rather than a time of day, so a client whose clock is a few seconds out still starts
/// on the same beat as the other.
/// </param>
/// <param name="Outcome">How it ended — see <c>DuelOutcome</c> — or null while it is on.</param>
/// <param name="WinnerId">Who won a duel point by it, or null.</param>
/// <param name="LeftBy">Who ended it by going: forfeited, declined or withdrew.</param>
/// <param name="Note">Why it was called off, when it was.</param>
/// <param name="WinnerMs">How long the winner took, when the board decided it.</param>
/// <param name="Version">How many changes it has been through; a later event has a higher one.</param>
public record DuelDto(
    string Id,
    string PuzzleId,
    string GeometryId,
    string Name,
    string Shape,
    string Clues,
    DuelPlayerDto Challenger,
    DuelPlayerDto Opponent,
    int Blanks,
    string State,
    long? StartsInMs,
    string? Outcome,
    string? WinnerId,
    string? LeftBy,
    string? Note,
    long? WinnerMs,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset? FinishedAt);

/// <summary>A player's board as it stands, reported as they play.</summary>
/// <param name="Values">One character per cell in cell-id order, <c>0</c> for an empty cell.</param>
public record DuelBoardRequestDto(string Values);
