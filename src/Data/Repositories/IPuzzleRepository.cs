namespace SudokuLib.Data.Repositories;

/// <summary>
/// Reading and writing puzzles.
/// <para>
/// The engine is not behind this interface and never should be: the store hands out value strings
/// and metadata, and <c>PuzzleService</c> keeps doing the solving. What moves here is only what the
/// file system was doing badly — finding puzzles, knowing what they are, and not storing the same
/// one twice.
/// </para>
/// </summary>
public interface IPuzzleRepository
{
    /// <summary>
    /// One puzzle by its url id, with its constraints and every rating it has. Null when there is
    /// no such puzzle.
    /// </summary>
    Task<Puzzle?> FindAsync(string publicId, CancellationToken cancellationToken = default);

    /// <summary>
    /// One puzzle by content hash, which is how an importer asks "do I already have this?".
    /// </summary>
    Task<Puzzle?> FindByContentHashAsync(string contentHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// The puzzles matching a query, ordered stably and paged.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A difficulty filter was given without a <see cref="PuzzleQuery.CatalogueHash"/>.
    /// </exception>
    Task<IReadOnlyList<Puzzle>> ListAsync(PuzzleQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// The matching puzzle rows and nothing else — no constraints, no ratings — in stored order, at
    /// most <see cref="PuzzleQuery.Take"/> of them.
    /// <para>
    /// For the operations that act on a whole match set rather than on a page of it: the bulk
    /// labelling, which changes one column on every row it touches and has no use for what
    /// <see cref="ListAsync"/> brings along. The query's own <c>Sort</c> and <c>Skip</c> are
    /// ignored — stored order is creation order, which is the order a dated series wants, and the
    /// other caller does not care.
    /// </para>
    /// </summary>
    Task<IReadOnlyList<Puzzle>> ListPlainAsync(PuzzleQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// How many puzzles match a query, ignoring its paging.
    /// </summary>
    Task<int> CountAsync(PuzzleQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// One puzzle drawn at random from the matches, or null when nothing matches. Paging on the
    /// query is ignored.
    /// </summary>
    Task<Puzzle?> RandomAsync(PuzzleQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a puzzle, or returns the one already stored with the same content.
    /// <para>
    /// Identity is the content hash, which this computes rather than trusting, so importing a corpus
    /// twice is a no-op and the same grid appearing in two corpora becomes one row. An existing row
    /// gains a solution or a name if it had none and the incoming copy has one; nothing else about
    /// it is overwritten, because the first import's provenance is as true as the second's.
    /// </para>
    /// </summary>
    Task<Puzzle> UpsertAsync(Puzzle puzzle, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a rating, replacing any the puzzle already has from the same technique catalogue.
    /// Ratings from other catalogues are left alone — they are the record of what earlier versions
    /// of the engine made of this puzzle.
    /// </summary>
    Task<Rating> SaveRatingAsync(Rating rating, CancellationToken cancellationToken = default);

    /// <summary>
    /// Puzzles with no rating from the given technique catalogue: the work queue for a rating pass
    /// after the catalogue changes. Only types the engine can actually solve are returned.
    /// <para>
    /// This is what makes a long rating run resumable. Each rating is saved as it is made, so the
    /// queue shrinks as the run proceeds and asking again after a stop — or after the process
    /// died — returns what is still outstanding rather than starting over.
    /// </para>
    /// </summary>
    /// <param name="collectionId">Only puzzles in this collection; null for all of them.</param>
    Task<IReadOnlyList<Puzzle>> NeedingRatingAsync(
        string catalogueHash,
        int limit,
        string? collectionId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// How many puzzles are still waiting for a rating from this catalogue.
    /// </summary>
    Task<int> CountNeedingRatingAsync(
        string catalogueHash,
        string? collectionId = null,
        CancellationToken cancellationToken = default);
}
