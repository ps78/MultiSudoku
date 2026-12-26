using System.Diagnostics;

namespace SudokuLib.Data.Import;

/// <summary>
/// Reads one corpus into the store.
/// <para>
/// A subclass supplies only what is specific to a file format: where the files are, and how to turn
/// them into <see cref="ImportCandidate"/>s. Everything that has to be right for the store to make
/// sense — identity, deduplication, validating the clues against the geometry, collection
/// membership — happens once, here.
/// </para>
/// <para>
/// Candidates are pulled lazily and stored in batches. The largest corpus is 3.1 million puzzles in
/// a 389 MB file; reading it into a list first, or committing one transaction per puzzle, would each
/// turn an import into an afternoon.
/// </para>
/// </summary>
public abstract class CorpusImporter
{
    #region Fields

    /// <summary>
    /// Puzzles per transaction. Large enough that the per-commit cost stops mattering, small enough
    /// that the change tracker does not fill up with a corpus.
    /// </summary>
    public const int DefaultBatchSize = 500;

    #endregion
    #region Public properties and methods

    /// <summary>Short name the CLI uses to select this importer.</summary>
    public abstract string Id { get; }

    /// <summary>What the corpus is, for the listing.</summary>
    public abstract string Description { get; }

    /// <summary>Provenance recorded on every puzzle this importer stores.</summary>
    public abstract SourceInfo Source { get; }

    /// <summary>The collections this importer fills.</summary>
    public abstract IReadOnlyList<CollectionInfo> Collections { get; }

    /// <summary>
    /// Whether the corpus files are present. A corpus that is not there is reported rather than
    /// thrown about: the players-forum set is 238 MB and deliberately not committed.
    /// </summary>
    public abstract bool IsAvailable { get; }

    /// <summary>
    /// Reads the corpus into the store, skipping anything already there.
    /// </summary>
    /// <param name="limit">Maximum candidates to read; -1 for all of them.</param>
    /// <param name="progress">Called with the running total after each batch.</param>
    public async Task<ImportReport> ImportAsync(
        PuzzleDbContext context,
        int limit = -1,
        int batchSize = DefaultBatchSize,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
            return ImportReport.Unavailable(Id);

        var stopwatch = Stopwatch.StartNew();

        // the id rather than the entity: each batch clears the change tracker, and a detached Source
        // handed to a new puzzle would be inserted a second time
        int sourceId = await EnsureSourceAsync(context, cancellationToken);
        await EnsureCollectionsAsync(context, cancellationToken);

        // clue length is the one thing a corpus can get wrong that the store cannot detect later:
        // a value string only means anything if it has one character per cell of its geometry
        var cellCounts = await context.PuzzleTypes
            .Where(t => t.Geometry != null)
            .Select(t => new { t.Id, Cells = t.Geometry!.CellCount })
            .ToDictionaryAsync(t => t.Id, t => t.Cells, cancellationToken);

        int read = 0, added = 0, present = 0, rejected = 0;

        foreach (var batch in Read(limit).Chunk(batchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var prepared = new List<(ImportCandidate candidate, Puzzle puzzle)>(batch.Length);

            foreach (var candidate in batch)
            {
                read++;

                var puzzle = ToPuzzle(candidate, sourceId);

                if (!cellCounts.TryGetValue(candidate.PuzzleTypeId, out int cells) ||
                    puzzle.Givens.Length != cells)
                {
                    rejected++;
                    continue;
                }

                prepared.Add((candidate, puzzle));
            }

            if (prepared.Count == 0)
            {
                progress?.Report(read);
                continue;
            }

            var (batchAdded, batchPresent) = await StoreAsync(context, prepared, cancellationToken);
            added += batchAdded;
            present += batchPresent;

            progress?.Report(read);
        }

        return new ImportReport(Id, true, read, added, present, rejected, stopwatch.Elapsed.TotalMilliseconds);
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// The corpus as a lazy sequence. Must not read the whole file into memory.
    /// </summary>
    protected abstract IEnumerable<ImportCandidate> Read(int limit);

    /// <summary>
    /// Takes the first <paramref name="limit"/> of a sequence, or all of it when the limit is
    /// negative.
    /// </summary>
    protected static IEnumerable<T> Limited<T>(IEnumerable<T> items, int limit) =>
        limit < 0 ? items : items.Take(limit);

    private static Puzzle ToPuzzle(ImportCandidate candidate, int sourceId)
    {
        var now = DateTimeOffset.UtcNow;

        var puzzle = new Puzzle
        {
            PuzzleTypeId = candidate.PuzzleTypeId,
            Givens = candidate.Givens,
            Name = candidate.Name,
            SourceId = sourceId,
            SourceRef = candidate.SourceRef,
            SourceDifficulty = candidate.SourceDifficulty,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var constraint in candidate.Constraints ?? [])
            puzzle.Constraints.Add(constraint);

        PuzzleIdentity.Apply(puzzle);

        return puzzle;
    }

    /// <summary>
    /// Stores one batch: a single query for what is already there, then one transaction for
    /// everything new.
    /// </summary>
    private static async Task<(int added, int present)> StoreAsync(
        PuzzleDbContext context,
        List<(ImportCandidate candidate, Puzzle puzzle)> prepared,
        CancellationToken cancellationToken)
    {
        var hashes = prepared.Select(p => p.puzzle.ContentHash).Distinct().ToList();

        var existing = await context.Puzzles
            .Where(p => hashes.Contains(p.ContentHash))
            .ToDictionaryAsync(p => p.ContentHash, cancellationToken);

        // the ids have to be a local list: a dictionary's values are not something EF can put in a
        // WHERE clause, and getting that wrong drags the whole membership table into memory
        var existingIds = existing.Values.Select(p => p.Id).ToList();

        HashSet<(string CollectionId, int PuzzleId)> known = [];

        if (existingIds.Count > 0)
        {
            var rows = await context.CollectionPuzzles
                .Where(cp => existingIds.Contains(cp.PuzzleId))
                .Select(cp => new { cp.CollectionId, cp.PuzzleId })
                .ToListAsync(cancellationToken);

            known = [.. rows.Select(row => (row.CollectionId, row.PuzzleId))];
        }

        int added = 0, present = 0;

        // puzzles this batch is about to insert, and the memberships already queued for them. A
        // puzzle has no id until the batch is saved, so both are keyed by content hash.
        var pending = new Dictionary<string, Puzzle>(StringComparer.Ordinal);
        var queued = new HashSet<(string CollectionId, string ContentHash)>();

        void Join(Puzzle puzzle, ImportCandidate candidate)
        {
            if (!queued.Add((candidate.CollectionId, puzzle.ContentHash)))
                return;

            // hung off the navigation rather than the key, so EF fills the id in on save
            context.CollectionPuzzles.Add(new CollectionPuzzle
            {
                CollectionId = candidate.CollectionId,
                Puzzle = puzzle,
                Ordinal = candidate.Ordinal
            });
        }

        foreach (var (candidate, puzzle) in prepared)
        {
            if (existing.TryGetValue(puzzle.ContentHash, out var stored))
            {
                present++;

                // a puzzle already in the store can still be new to this collection — the same grid
                // turning up in a second corpus is exactly the case content-addressing exists for
                if (known.Add((candidate.CollectionId, stored.Id)))
                    context.CollectionPuzzles.Add(new CollectionPuzzle
                    {
                        CollectionId = candidate.CollectionId,
                        PuzzleId = stored.Id,
                        Ordinal = candidate.Ordinal
                    });

                continue;
            }

            // A corpus can repeat itself within one batch, and two rows with one content hash is a
            // failed insert rather than a duplicate — but the repeat can still name a collection the
            // first one did not, so it joins rather than being dropped.
            if (pending.TryGetValue(puzzle.ContentHash, out var alreadyAdding))
            {
                present++;
                Join(alreadyAdding, candidate);
                continue;
            }

            context.Puzzles.Add(puzzle);
            pending[puzzle.ContentHash] = puzzle;
            added++;

            Join(puzzle, candidate);
        }

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();

        return (added, present);
    }

    private async Task<int> EnsureSourceAsync(PuzzleDbContext context, CancellationToken cancellationToken)
    {
        var stored = await context.Sources.FirstOrDefaultAsync(s => s.Name == Source.Name, cancellationToken);

        if (stored is null)
        {
            stored = new Source { Name = Source.Name };
            context.Sources.Add(stored);
        }

        stored.Url = Source.Url;
        stored.Licence = Source.Licence;
        stored.ImportedAt = DateTimeOffset.UtcNow;

        await context.SaveChangesAsync(cancellationToken);

        return stored.Id;
    }

    private async Task EnsureCollectionsAsync(PuzzleDbContext context, CancellationToken cancellationToken)
    {
        var stored = await context.Collections.ToDictionaryAsync(c => c.Id, cancellationToken);

        foreach (var collection in Collections)
        {
            if (stored.TryGetValue(collection.Id, out var existing))
            {
                existing.Name = collection.Name;
                existing.Description = collection.Description;
                existing.SortOrder = collection.SortOrder;

                // An importer owns its collections, so a rename of one would be undone on the next
                // run — which is what the flag is normally false for. The importer says which,
                // rather than this saying it for all of them: see CollectionInfo.Editable.
                existing.Editable = collection.Editable;
                continue;
            }

            context.Collections.Add(new Collection
            {
                Id = collection.Id,
                Name = collection.Name,
                Description = collection.Description,
                SortOrder = collection.SortOrder,
                Editable = collection.Editable,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    #endregion
}
