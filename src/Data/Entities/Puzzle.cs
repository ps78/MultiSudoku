namespace SudokuLib.Data.Entities;

/// <summary>
/// One puzzle: a <see cref="PuzzleType"/>, the clues it comes with, and where it came from.
/// <para>
/// The clues stay a flat value string — one character per cell in <c>Cell.Id</c> order, <c>0</c> for
/// empty. That is what the core reads and writes, what the wire format carries and what the bundled
/// files use, and a <c>Symbol</c> is a <c>char</c> so it stretches to the 64 symbols a
/// <c>SymbolSet</c> can hold. Clues that are not a symbol in a cell — a sandwich total, an even/odd
/// shading — are <see cref="PuzzleConstraint"/>s, so no second clue table is needed.
/// </para>
/// </summary>
public class Puzzle
{
    /// <summary>Surrogate key. Joins use it; nothing outside the database should.</summary>
    public int Id { get; set; }

    /// <summary>
    /// What urls use: the first 16 characters of <see cref="ContentHash"/>. Derived rather than
    /// random so that re-importing a corpus produces the same links, and unique so that the
    /// vanishingly unlikely collision is a failed insert rather than a silent alias.
    /// <para>
    /// Computed on the way in by <see cref="Repositories.IPuzzleRepository.UpsertAsync"/>, so a
    /// caller building a puzzle to store leaves it alone.
    /// </para>
    /// </summary>
    public string PublicId { get; set; } = "";

    /// <summary>
    /// Canonical hash of the type, the clues and the constraints — see <see cref="PuzzleContentHash"/>.
    /// Identity is by content, so importing the same grid twice, or from two corpora, produces one
    /// row rather than a duplicate. Replaces the array index that used to serve as an id.
    /// <para>
    /// Computed rather than accepted: <see cref="Repositories.IPuzzleRepository.UpsertAsync"/> fills
    /// it in from the content, and a value set by a caller is overwritten.
    /// </para>
    /// </summary>
    public string ContentHash { get; set; } = "";

    public required string PuzzleTypeId { get; set; }

    public PuzzleType? PuzzleType { get; set; }

    /// <summary>Free-form name. Null for a corpus puzzle that never had one.</summary>
    /// <remarks>
    /// The importer's, not the user's: <c>CorpusImporter</c> writes whatever the corpus called the
    /// puzzle, and a re-import writes it again. Anything a person types belongs in
    /// <see cref="Label"/>, which nothing but they can change.
    /// </remarks>
    public string? Name { get; set; }

    /// <summary>
    /// What a person calls this puzzle. Null until somebody names one, which is the normal case.
    /// <para>
    /// Shown wherever the <see cref="PublicId"/> would otherwise be. The id is a content hash and
    /// says nothing about the puzzle, so a library of one's own is a list of sixteen-character hex
    /// strings until this exists.
    /// </para>
    /// <para>
    /// <b>Separate from <see cref="Name"/> on purpose.</b> Name is the corpus's, and the next import
    /// overwrites it — the same argument that stops an importer's collection being renamed. This one
    /// is the user's and nothing else writes it, so it may be set on an imported puzzle as safely as
    /// on a hand-made one. It is also not part of <see cref="ContentHash"/>, so renaming a puzzle
    /// leaves it the same puzzle, at the same url, with its ratings intact.
    /// </para>
    /// </summary>
    public string? Label { get; set; }

    /// <summary>
    /// The clues: one character per cell in cell-id order, <c>0</c> for an empty cell.
    /// </summary>
    public required string Givens { get; set; }

    /// <summary>
    /// The solved grid, same width as <see cref="Givens"/>. Null when it has not been computed.
    /// Stored because recomputing it on every request is work the database can simply remember.
    /// </summary>
    public string? Solution { get; set; }

    /// <summary>
    /// Alphabet override, when this puzzle does not use its geometry's default — letters rather
    /// than digits, say. Null is the common case.
    /// </summary>
    public string? Symbols { get; set; }

    /// <summary>
    /// Number of non-empty cells in <see cref="Givens"/>. Denormalised because it is wanted on
    /// every listing and derivable only by scanning the string.
    /// </summary>
    public int GivenCount { get; set; }

    public int? SourceId { get; set; }

    public Source? Source { get; set; }

    /// <summary>Where in the source this came from, e.g. <c>easy.opensudoku:37</c>.</summary>
    public string? SourceRef { get; set; }

    /// <summary>
    /// The difficulty the source claimed, kept verbatim and untrusted. It is not comparable with a
    /// <see cref="Rating"/>, which is what this engine measured; keeping the two apart is the point.
    /// </summary>
    public string? SourceDifficulty { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// The variant constraints this puzzle carries — cages, thermometers, outside clues. Empty for a
    /// classic puzzle. Ordered by <see cref="PuzzleConstraint.Ordinal"/>, which is a display order
    /// and deliberately not part of identity.
    /// </summary>
    public List<PuzzleConstraint> Constraints { get; } = [];

    /// <summary>
    /// What the engine made of this puzzle, one row per technique catalogue it was rated against.
    /// </summary>
    public List<Rating> Ratings { get; } = [];

    public List<CollectionPuzzle> Collections { get; } = [];

    public override string ToString() => $"{PuzzleTypeId}/{PublicId}";
}
