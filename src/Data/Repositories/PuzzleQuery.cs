namespace SudokuLib.Data.Repositories;

/// <summary>
/// What to look for when listing puzzles. Every filter is optional and they combine with and.
/// <para>
/// This is the shape of question the file-based library could not answer at all: "a hard 9x9 from
/// the cross collection, the second page of them". Difficulty in particular was unaskable, because
/// it lived in a file name that nothing read.
/// </para>
/// </summary>
public record PuzzleQuery
{
    /// <summary>Only puzzles of this type.</summary>
    public string? PuzzleTypeId { get; init; }

    /// <summary>Only puzzles whose type is built on this geometry.</summary>
    public string? GeometryId { get; init; }

    /// <summary>Only puzzles in this collection.</summary>
    public string? CollectionId { get; init; }

    /// <summary>Only puzzles imported from this source.</summary>
    public string? SourceName { get; init; }

    /// <summary>
    /// Only puzzles whose current rating puts them at exactly this level — the combined one, which
    /// is the harder of the techniques the solve needed and the effort it took. Not
    /// <c>Rating.MaxLevel</c>: filtering on the technique alone put 72 of the hundred bundled "hard"
    /// puzzles in the same bucket as all hundred "easy" ones.
    /// </summary>
    public SolverStrategyLevel? Level { get; init; }

    /// <summary>
    /// Only puzzles the human solver did (true) or did not (false) finish — the latter being what
    /// the old corpus labelled <c>machine</c>.
    /// </summary>
    public bool? Solved { get; init; }

    /// <summary>
    /// Only puzzles somebody has named (true) or has not (false).
    /// <para>
    /// Not a question a listing asks — the label ordering already brings the named to the front —
    /// but the one the bulk labelling operations are built on: naming a collection's puzzles by
    /// date is "the ones with no name yet, oldest first", and clearing names is the opposite half.
    /// A column on the puzzle, so it needs no catalogue hash and leaves nothing out.
    /// </para>
    /// </summary>
    public bool? Labelled { get; init; }

    /// <summary>
    /// Only the puzzles somebody has named exactly this.
    /// <para>
    /// The other half of <see cref="Labelled"/>: that one asks whether there is a name at all, and
    /// this one asks for a particular one. It is what a dated series is addressed by — the daily
    /// challenge of a given day is "the puzzles of this collection labelled <c>2026-09-14</c>" —
    /// and it rides the partial index on the column, which only covers the rows that have one.
    /// </para>
    /// <para>
    /// An exact match, not a prefix: a label is what a person typed, and matching part of one would
    /// make <c>2026-09-1</c> mean eleven different days.
    /// </para>
    /// </summary>
    public string? Label { get; init; }

    /// <summary>
    /// Only puzzles whose current rating cost at least this much — <c>Rating.TotalScore</c>, every
    /// deduction in the solve added up.
    /// <para>
    /// A bound rather than a word, because the total is a number and the questions worth asking of
    /// it are ranges: "the twenty cheapest solves in this collection" is not a difficulty. It grows
    /// with the grid, unlike <c>Rating.Effort</c>, so a bound that means "hard" for a 9x9 means
    /// "trivial" for a 5-cross.
    /// </para>
    /// <para>
    /// Only meaningful together with <c>Solved = true</c>. On a solve that did not finish the total
    /// is the sum over the deductions it managed, which measures how far the catalogue got rather
    /// than what the puzzle costs — and measures it backwards. The api layer sets both.
    /// </para>
    /// </summary>
    public int? MinTotalScore { get; init; }

    /// <summary>Only puzzles whose current rating cost at most this much.</summary>
    public int? MaxTotalScore { get; init; }

    /// <summary>
    /// Public ids to leave out, or null to leave nothing out.
    /// <para>
    /// The one filter here that subtracts rather than narrows, and the only one whose set comes
    /// from outside the store: "a puzzle I have not had" is a fact about a player and about this
    /// browser, and neither is a column. A random draw is what it exists for — a listing that
    /// hid rows would be a page whose numbers did not add up.
    /// </para>
    /// <para>
    /// Matched on <c>Puzzle.PublicId</c>, which is the content hash, because that is the only
    /// identity the other two stores — the user database and a browser's local saves — can name a
    /// puzzle by.
    /// </para>
    /// </summary>
    public IReadOnlyCollection<string>? ExcludePublicIds { get; init; }

    /// <summary>
    /// Only puzzles whose current rating used at least one technique being learnt and none outside
    /// what the player can be expected to find. Null asks nothing.
    /// </summary>
    public TechniqueRequirement? Techniques { get; init; }

    /// <summary>
    /// Which technique catalogue counts as current. Required whenever <see cref="Level"/>,
    /// <see cref="Solved"/>, a total-score bound or a <see cref="Sort"/> over a rating is set,
    /// because a rating means nothing without the catalogue that measured it — a filter against
    /// ratings from an older catalogue would answer confidently and wrongly.
    /// </summary>
    public string? CatalogueHash { get; init; }

    /// <summary>
    /// What to order the matches by. Every ordering is tie-broken by the surrogate key, so paging
    /// stays stable however many rows share a score.
    /// <para>
    /// A key read off a rating only reaches the puzzles that have a current one: ordering by a
    /// measurement cannot place the unmeasured, and putting three million of them at one end is not
    /// an answer. The api layer decides what else that implies — a cost is a question about a solve,
    /// so ordering by one only reaches the solves that finished.
    /// </para>
    /// <para>
    /// <see cref="PuzzleSort.Label"/> is the default and is <i>not</i> such a key: a label is a
    /// column on the puzzle, so ordering by one leaves nothing out and the unlabelled simply come
    /// last.
    /// </para>
    /// </summary>
    public PuzzleSort Sort { get; init; } = PuzzleSort.Label;

    /// <summary>Whether to order the other way. Unknown values stay last either way.</summary>
    public bool Descending { get; init; }

    /// <summary>How many matches to skip. Paging is ordered by the surrogate key, so it is stable.</summary>
    public int Skip { get; init; }

    /// <summary>How many matches to return.</summary>
    public int Take { get; init; } = 50;
}

/// <summary>
/// Which techniques a solve may and must have used, as masks over <c>TechniqueBits</c>.
///
/// <para>
/// Two tests rather than one, because a teaching puzzle has to be both interesting and finishable:
/// <paramref name="Learning"/> is what the player came to practise and the solve has to contain at
/// least one of it, and <paramref name="Allowed"/> is everything they can be expected to find,
/// which the solve must not step outside. The second is the binding one — a puzzle needing an
/// X-Wing is easy to come by, and one needing an X-Wing and nothing the player has not met is not.
/// </para>
/// <para>
/// Masks rather than slugs so that the store never has to know what a technique is called. The
/// translation happens once, in <c>PuzzleLibrary.ToQuery</c>, beside the rest of the vocabulary.
/// </para>
/// </summary>
/// <param name="Learning">At least one of these must have been used. Never 0.</param>
/// <param name="Allowed">Nothing outside these may have been used. Includes <paramref name="Learning"/>.</param>
public readonly record struct TechniqueRequirement(long Learning, long Allowed);
