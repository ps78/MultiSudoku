namespace SudokuLib.Api.Contracts;

/// <summary>
/// Keeping a puzzle read off paper: the shape and the clues, and nothing else — never the picture,
/// and never what was written on the page, which is a game rather than the puzzle.
/// </summary>
/// <param name="GeometryId">The shape, e.g. <c>standard-9x9</c>.</param>
/// <param name="Values">The clues, one character per cell in cell-id order, <c>0</c> or <c>.</c> for none.</param>
/// <param name="Label">What the player calls it, or null. Theirs alone: somebody else who scans the same page names it for themselves.</param>
public record ScanRequestDto(string GeometryId, string Values, string? Label = null);

/// <summary>
/// What became of a scan the server was asked to keep.
/// </summary>
/// <param name="PuzzleId">The puzzle's id, to open it by: the corpus's, or the scan's.</param>
/// <param name="Outcome">
/// <c>library</c> when the corpus already has the puzzle — nothing was copied, and this is that
/// puzzle; <c>kept</c> when it is new and was added; <c>shared</c> when somebody else had scanned it
/// first and this player now has it too; <c>again</c> when this player had scanned it before.
/// </param>
/// <param name="Label">
/// For a puzzle in the library, what the library calls it ("2026-10-09"); for a scan, what this
/// player calls it.
/// </param>
/// <param name="Rating">What the engine measured of it.</param>
/// <param name="FirstScannedBy">Who scanned it first, by name, for a scan; null for a library puzzle.</param>
public record ScanResultDto(
    string PuzzleId,
    string GeometryId,
    string Outcome,
    string? Label,
    RatingDto? Rating,
    string? FirstScannedBy);

/// <summary>
/// One puzzle in a player's <i>Scanned</i> list: one they scanned, or one a friend did.
/// </summary>
/// <param name="Label">This player's name for it; failing that, the name a friend who scanned it gave it.</param>
/// <param name="Mine">Whether this player scanned it themselves, which is what lets them name it.</param>
/// <param name="ScannedAt">When this player scanned it — or, for a friend's, when the friend did.</param>
/// <param name="ScannedBy">The names of everybody in the reader's circle who scanned it, the reader included.</param>
/// <param name="FirstScannedBy">The name of whoever scanned it first, who may be outside the circle.</param>
public record ScannedPuzzleDto(
    string PuzzleId,
    string GeometryId,
    string Givens,
    string? Label,
    RatingDto? Rating,
    bool Mine,
    DateTimeOffset ScannedAt,
    IReadOnlyList<string> ScannedBy,
    string? FirstScannedBy);

/// <summary>Naming a scanned puzzle in your own list, or clearing the name with null or a blank.</summary>
public record ScanLabelRequestDto(string? Label);
