namespace SudokuLib.Api.Contracts;

/// <summary>
/// Somebody who plays, and how much of the store they have got through.
/// </summary>
/// <param name="Id">Stable id used in urls, e.g. <c>player-1</c>.</param>
/// <param name="Solved">How many puzzles this player has solved.</param>
public record PlayerDto(string Id, string Name, int Solved, DateTimeOffset CreatedAt);

/// <summary>
/// Creating a player.
/// </summary>
/// <param name="Id">
/// Url-safe id. Derived from the name when omitted, which is the normal case. A player is never
/// moved to a new id: their results name them.
/// </param>
public record PlayerRequestDto(string Name, string? Id = null);

/// <summary>
/// What one player has made of one puzzle: their first solve of it, and how often they have done it.
/// </summary>
/// <param name="ElapsedMs">How long the first solve took, by the player's own clock.</param>
/// <param name="HintsUsed">
/// How many <i>distinct</i> hints that solve needed. Asking twice for the same hint is asking once
/// — the second press is told nothing new — so this counts what was learned rather than what was
/// pressed.
/// </param>
/// <param name="MarksFilled">
/// Whether that solve had its pencil marks filled in by the app rather than written out by hand.
/// Recorded for the same reason hints are: it is help, and two times are not comparable when only
/// one of them did the bookkeeping.
/// </param>
/// <param name="FirstSolvedAt">When this puzzle was first solved, which is the solve this describes.</param>
/// <param name="LastSolvedAt">When it was last finished. The same as the first until it is done again.</param>
/// <param name="Solves">How many times this player has finished it. At least 1.</param>
/// <param name="PuzzleLabel">What the puzzle is called, or null when nobody has named it.</param>
/// <param name="InStore">
/// Whether the puzzle this solve is about is still in the corpus. False means the record stands but
/// the library's copy is gone — a deleted puzzle, or a corpus this record predates — so there is
/// nothing to ask for by id and nothing measured it. What it must never mean is leaving the solve
/// out, because the evening still happened.
/// </param>
/// <param name="Values">
/// The puzzle's clues, one character per cell, from the copy this store kept when it was solved.
/// <para>
/// Carried only when <paramref name="InStore"/> is false, because that is the only case a client
/// cannot answer by asking for the puzzle by id — and sending a few hundred characters on every row
/// of a career to cover it would be paying for the rare case everywhere. Null as well for a solve
/// old enough that no copy was ever taken and whose puzzle had already left the corpus by the time
/// the backfill ran: the one case where a finished puzzle really cannot be shown again.
/// </para>
/// </param>
/// <param name="Checks">
/// How many distinct boards that solve was checked on. Checking twice without changing anything is
/// asking the same question twice, so it counts once — the same rule as the hints.
/// </param>
/// <param name="PlayerName">
/// Who this is, by name — filled in on a leaderboard, where a row is about somebody other than the
/// reader, and left out of a player's own history, where it would say the same thing on every row.
/// </param>
/// <param name="CollectionIds">
/// The collections the puzzle is in, on the circle's list of results, which the central leaderboard
/// sorts into the daily, weekly, monthly and surprise families by their names. Empty for a puzzle
/// the corpus no longer has; null everywhere else, where nothing asks.
/// </param>
/// <param name="Collaborative">
/// Whether the first solve was made together with a friend on a shared board. Both players are
/// filed the whole solve; this is what says it was not one person's work.
/// </param>
public record PlayerResultDto(
    string PlayerId,
    string PuzzleId,
    long ElapsedMs,
    int HintsUsed,
    DateTimeOffset FirstSolvedAt,
    DateTimeOffset LastSolvedAt,
    int Solves,
    string? PuzzleLabel = null,
    string? GeometryId = null,
    RatingDto? Rating = null,
    bool InStore = true,
    string? Values = null,
    bool MarksFilled = false,
    int Checks = 0,
    string? PlayerName = null,
    IReadOnlyList<string>? CollectionIds = null,
    bool Collaborative = false);

/// <summary>
/// Recording that a player has finished a puzzle.
/// </summary>
/// <param name="PuzzleId">The puzzle's public id.</param>
/// <param name="ElapsedMs">
/// What the player's clock read. Theirs rather than the server's: the clock stops when they leave
/// the puzzle, so it measures time spent on it and not time since they opened it, and only the
/// client knows the difference.
/// </param>
/// <param name="HintsUsed">
/// How many distinct hints it took. The client keeps the set, because only the client can tell a
/// second press of Hint from a second hint — the server answers both identically.
/// </param>
/// <param name="MarksFilled">
/// Whether the player had the app fill the pencil marks in. Only the client knows: the fill is a
/// board edit like any other, and what reaches this host afterwards is a finished grid that looks
/// the same either way. Defaulted so that a client older than this reads as not having said, which
/// is the same shape every added field here takes.
/// </param>
/// <param name="Checks">
/// How many distinct boards the player asked to have checked. Kept by the client for the same reason
/// the hints are: only it can tell a second press from a second question.
/// </param>
public record RecordSolveRequestDto(
    string PuzzleId, long ElapsedMs, int HintsUsed, bool MarksFilled = false, int Checks = 0);

/// <summary>
/// A board a player put aside to come back to: one per player per puzzle, replaced by saving again.
/// </summary>
/// <param name="PuzzleId">The puzzle's public id.</param>
/// <param name="Values">The values, one character per cell in cell-id order, <c>0</c> for an empty cell.</param>
/// <param name="Marks">
/// The pencil marks, one entry per cell in cell-id order, the symbols marked there run together — the
/// shape <see cref="HintRequestDto.Marks"/> has.
/// </param>
/// <param name="SavedAt">When it was saved, so that going back to it can say which board it is.</param>
public record RestorePointDto(
    string PuzzleId,
    string Values,
    IReadOnlyList<string> Marks,
    DateTimeOffset SavedAt);

/// <summary>
/// Putting a board aside. Replaces whatever restore point the player had on that puzzle.
/// </summary>
/// <param name="Values">The board as it stands, one character per cell.</param>
/// <param name="Marks">One entry per cell, the symbols marked there run together; empty for none.</param>
public record SaveRestorePointRequestDto(string Values, IReadOnlyList<string> Marks);

/// <summary>
/// How one puzzle has gone for the reader and their friends, quickest first solve first.
/// <para>
/// The multiplayer question, asked of a single puzzle. It needs no schema of its own: results are
/// keyed by player and puzzle, so a race is a query. Who is on it is decided by who is asking — a
/// stranger's solves are not theirs to see.
/// </para>
/// </summary>
public record PuzzleLeaderboardDto(string PuzzleId, IReadOnlyList<PlayerResultDto> Results);

/// <summary>
/// One board in a game's undo stack: the same two halves a restore point has.
/// </summary>
public record BoardDto(string Values, IReadOnlyList<string> Marks);

/// <summary>
/// A game in progress as a list shows it: enough to say what it is and how far in, and to open it
/// again, without the board, the notes or the undo stack.
/// </summary>
/// <param name="Clues">The puzzle's clues, so a client can lay the board out without asking the corpus.</param>
/// <param name="Filled">How many cells hold a value, clues included.</param>
/// <param name="Total">How many cells the board has.</param>
/// <param name="Rating">What the corpus says the puzzle is worth, while it still has the puzzle.</param>
/// <param name="SourceDifficulty">What the corpus the puzzle came from claimed about it, if anything.</param>
public record SavedGameSummaryDto(
    string PuzzleId,
    string GeometryId,
    string Name,
    string Clues,
    int Filled,
    int Total,
    long ElapsedMs,
    DateTimeOffset StartedAt,
    DateTimeOffset SavedAt,
    RatingDto? Rating = null,
    string? SourceDifficulty = null);

/// <summary>
/// A game in progress, whole: everything needed to carry on exactly where it was left.
/// </summary>
/// <param name="History">The undo stack, oldest first.</param>
/// <param name="HintKeys">The distinct hints this attempt has had, by identity.</param>
/// <param name="CheckKeys">The distinct boards this attempt has been checked on, by identity.</param>
public record SavedGameDto(
    string PuzzleId,
    string GeometryId,
    string Name,
    string Clues,
    string Values,
    IReadOnlyList<string> Marks,
    IReadOnlyList<BoardDto> History,
    long ElapsedMs,
    IReadOnlyList<string> HintKeys,
    IReadOnlyList<string> CheckKeys,
    bool MarksFilled,
    DateTimeOffset StartedAt,
    DateTimeOffset SavedAt);

/// <summary>
/// Saving a game in progress. Replaces whatever this player had saved on that puzzle.
/// </summary>
/// <param name="Name">What the app calls the puzzle, so the list of games can say the same.</param>
/// <param name="History">The undo stack, oldest first. Only the most recent steps are worth sending.</param>
public record SaveGameRequestDto(
    string Name,
    string Values,
    IReadOnlyList<string> Marks,
    IReadOnlyList<BoardDto>? History = null,
    long ElapsedMs = 0,
    IReadOnlyList<string>? HintKeys = null,
    IReadOnlyList<string>? CheckKeys = null,
    bool MarksFilled = false);
