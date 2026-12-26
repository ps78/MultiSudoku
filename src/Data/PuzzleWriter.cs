namespace SudokuLib.Data;

/// <summary>
/// Puts a puzzle this installation made into the store.
/// <para>
/// Generated puzzles used to be files: a value string, a workbook beside it, and a name carrying an
/// auto-incremented number and the difficulty the generator happened to measure. Every part of that
/// was load-bearing and none of it was durable — the number depended on what was already in the
/// directory, and the difficulty went stale the moment a technique was re-rated.
/// </para>
/// <para>
/// A row replaces all of it. Identity is the content, so generating the same grid twice stores it
/// once; the difficulty is a <see cref="Rating"/> keyed by the technique catalogue that produced it;
/// and the workbook is made on demand by <c>multisudoku export</c>, because a printable artefact is
/// not data.
/// </para>
/// </summary>
public class PuzzleWriter(PuzzleDbContext context)
{
    #region Fields

    /// <summary>Provenance recorded on puzzles a generator produced.</summary>
    public const string SourceName = "generated";

    /// <summary>Provenance recorded on puzzles a person laid out in the builder.</summary>
    public const string UserSourceName = "user";

    /// <summary>Collection generated puzzles join unless another is named.</summary>
    public const string DefaultCollectionId = "generated";

    private readonly PuzzleRepository _repository = new(context);

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Stores a generated puzzle and puts it in a collection, creating the source and the collection
    /// if this is the first one.
    /// </summary>
    /// <param name="sourceRef">
    /// Which run produced it. A generating run is worth being able to find again, and this is where
    /// that belongs — not in a name, which is what the file-based scheme had to use.
    /// </param>
    /// <returns>The stored puzzle, and whether it was new. False means the generator produced a grid
    /// that was already in the store.</returns>
    public async Task<(Puzzle Puzzle, bool Added)> StoreAsync(
        string puzzleTypeId,
        string givens,
        string? solution = null,
        string? sourceRef = null,
        string collectionId = DefaultCollectionId,
        string? collectionName = null,
        string sourceName = SourceName,
        string? name = null,
        CancellationToken cancellationToken = default)
    {
        int sourceId = await EnsureSourceAsync(sourceName, cancellationToken);
        await EnsureCollectionAsync(collectionId, collectionName, cancellationToken);

        var candidate = new Puzzle
        {
            PuzzleTypeId = puzzleTypeId,
            Givens = givens,
            Solution = solution,
            Name = name,
            SourceId = sourceId,
            SourceRef = sourceRef
        };

        // identity first, so "was this new?" is one lookup on the content hash rather than a guess
        // from counting rows before and after
        PuzzleIdentity.Apply(candidate);
        bool existed = await context.Puzzles
            .AnyAsync(p => p.ContentHash == candidate.ContentHash, cancellationToken);

        var puzzle = await _repository.UpsertAsync(candidate, cancellationToken);
        bool added = !existed;

        if (!await context.CollectionPuzzles
                .AnyAsync(cp => cp.CollectionId == collectionId && cp.PuzzleId == puzzle.Id, cancellationToken))
        {
            context.CollectionPuzzles.Add(new CollectionPuzzle
            {
                CollectionId = collectionId,
                PuzzleId = puzzle.Id
            });

            await context.SaveChangesAsync(cancellationToken);
        }

        return (puzzle, added);
    }

    /// <summary>
    /// Records what a solve that has already happened found, replacing any rating the puzzle has
    /// from the same technique catalogue.
    /// </summary>
    public Task<Rating> SaveRatingAsync(
        Puzzle puzzle,
        HumanStrategy strategy,
        SolutionState state,
        double elapsedMs,
        string catalogueHash,
        CancellationToken cancellationToken = default) =>
        _repository.SaveRatingAsync(
            PuzzleAnalyser.ToRating(puzzle.Id, strategy, state, elapsedMs, catalogueHash),
            cancellationToken);

    /// <summary>
    /// The puzzle type built on a geometry of this kind and block shape, or null when the catalogue
    /// has none.
    /// <para>
    /// The database is the registry, so this asks it rather than mapping a block size to an id in
    /// code. A shape nobody has seeded has no type to store a puzzle against, and saying so is more
    /// use than inventing one.
    /// </para>
    /// </summary>
    public async Task<PuzzleType?> FindTypeAsync(
        string kind,
        RowCol blockSize,
        CancellationToken cancellationToken = default)
    {
        // GeometryFactory writes the parameters, and the seed stores what it wrote, so comparing the
        // rendered json is comparing the recipe rather than parsing every row to find out
        string parameters = GeometryFactory.Parameters(blockSize);

        return await context.PuzzleTypes
            .Where(t => t.Geometry != null && t.Geometry.Kind == kind && t.Geometry.Parameters == parameters)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// The puzzle type built on a named geometry, or null when nothing is. When several are, the
    /// first in catalogue order wins — a killer 9x9 and a classic 9x9 share a shape, and a generator
    /// asking only for a shape means the plain one.
    /// </summary>
    public Task<PuzzleType?> FindTypeForGeometryAsync(
        string geometryId,
        CancellationToken cancellationToken = default) =>
        context.PuzzleTypes
            .Where(t => t.GeometryId == geometryId)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Id)
            .FirstOrDefaultAsync(cancellationToken);

    #endregion
    #region Private and protected members

    private async Task<int> EnsureSourceAsync(string sourceName, CancellationToken cancellationToken)
    {
        var source = await context.Sources.FirstOrDefaultAsync(s => s.Name == sourceName, cancellationToken);

        if (source is null)
        {
            string licence = sourceName == UserSourceName
                ? "Created in this installation"
                : "Generated by MultiSudoku";

            source = new Source { Name = sourceName, Licence = licence };
            context.Sources.Add(source);
        }

        source.ImportedAt = DateTimeOffset.UtcNow;
        await context.SaveChangesAsync(cancellationToken);

        return source.Id;
    }

    private async Task EnsureCollectionAsync(
        string collectionId,
        string? collectionName,
        CancellationToken cancellationToken)
    {
        var existing = await context.Collections
            .FirstOrDefaultAsync(c => c.Id == collectionId, cancellationToken);

        if (existing is not null)
        {
            // a collection this installation writes into is its own, whatever created it first
            existing.Editable = true;
            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        context.Collections.Add(new Collection
        {
            Id = collectionId,
            Name = collectionName ?? collectionId,
            Description = "Puzzles generated by this installation",
            SortOrder = 500,
            Editable = true,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await context.SaveChangesAsync(cancellationToken);
    }

    #endregion
}
