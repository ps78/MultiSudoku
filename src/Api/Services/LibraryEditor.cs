using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Repositories;

namespace SudokuLib.Api.Services;

/// <summary>
/// The write side of the library: making collections, and putting puzzles and ratings into them.
/// <para>
/// Kept apart from <see cref="PuzzleLibrary"/>, which only reads. The distinction that matters here
/// is <see cref="Collection.Editable"/>: a collection an importer owns is not the user's to rename,
/// because the next import would either undo the rename or fight with it. Everything this class
/// changes is refused on a collection that is not editable.
/// </para>
/// </summary>
/// <param name="measurements">
/// Human solves this process has already run. <see cref="SavePuzzleAsync"/> consults it so that a
/// puzzle measured in the builder while it was still a draft arrives in the library already rated.
/// Optional, and a miss is only a puzzle that has yet to be rated.
/// </param>
public class LibraryEditor(PuzzleDbContext context, PuzzleService puzzles, RatingMemo? measurements = null)
{
    #region Fields

    /// <summary>Where a puzzle goes when the builder saves one without naming a collection.</summary>
    public const string DefaultUserCollectionId = "my-puzzles";

    /// <summary>
    /// Longest label a puzzle may carry, matching the column. Checked here so an over-long one is a
    /// 400 that says so rather than whatever the database makes of it.
    /// </summary>
    public const int MaxLabelLength = 128;

    private readonly PuzzleWriter _writer = new(context);
    private readonly PuzzleRepository _repository = new(context);

    #endregion
    #region Collections

    /// <summary>
    /// Creates a collection the user owns.
    /// </summary>
    /// <exception cref="InvalidOperationException">A collection with that id already exists.</exception>
    /// <exception cref="ArgumentException">The name is empty, or produces no usable id.</exception>
    public async Task<CollectionDto> CreateCollectionAsync(
        CollectionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        string name = RequireName(request.Name);
        string id = Slugs.From(request.Id ?? name);

        if (id.Length == 0)
            throw new ArgumentException($"'{request.Name}' does not produce a usable collection id.");

        if (await context.Collections.AnyAsync(c => c.Id == id, cancellationToken))
            throw new InvalidOperationException($"A collection '{id}' already exists.");

        var collection = new Collection
        {
            Id = id,
            Name = name,
            Description = request.Description,
            Editable = true,
            SortOrder = 900,
            CreatedAt = DateTimeOffset.UtcNow
        };

        context.Collections.Add(collection);
        await context.SaveChangesAsync(cancellationToken);

        return new CollectionDto(collection.Id, collection.Name, collection.Description, 0, true);
    }

    /// <summary>
    /// Renames a collection. The id never changes: memberships and links name it.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such collection.</exception>
    /// <exception cref="InvalidOperationException">The collection belongs to an importer.</exception>
    public async Task<CollectionDto> RenameCollectionAsync(
        string id,
        CollectionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var collection = await RequireEditableAsync(id, cancellationToken);

        collection.Name = RequireName(request.Name);
        if (request.Description is not null)
            collection.Description = request.Description;

        await context.SaveChangesAsync(cancellationToken);

        int count = await context.CollectionPuzzles.CountAsync(cp => cp.CollectionId == id, cancellationToken);

        return new CollectionDto(collection.Id, collection.Name, collection.Description, count, true);
    }

    /// <summary>
    /// Deletes a collection. The puzzles in it are not deleted — only the membership rows are, which
    /// the schema cascades. A puzzle that ends up in no collection is still findable by its id.
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such collection.</exception>
    /// <exception cref="InvalidOperationException">The collection belongs to an importer.</exception>
    public async Task DeleteCollectionAsync(string id, CancellationToken cancellationToken = default)
    {
        var collection = await RequireEditableAsync(id, cancellationToken);

        context.Collections.Remove(collection);
        await context.SaveChangesAsync(cancellationToken);
    }

    #endregion
    #region Puzzles

    /// <summary>
    /// Stores a puzzle laid out in the builder, and puts it in a collection.
    /// <para>
    /// Identity is the content, as it is for everything else in the store, so saving the same grid
    /// twice is one puzzle in one collection rather than two rows.
    /// </para>
    /// <para>
    /// A rating this process already measured of the same clues is written against it here. The
    /// builder rates a draft the moment <b>Check</b> finds it proper, and that measurement used to
    /// die with the draft: the puzzle it described had no identity yet, so the rating had nothing to
    /// attach to and saving produced an unrated row. It has an identity now — this is where it gets
    /// one — and re-running a solve whose answer is already known would cost up to half a minute on
    /// a cross puzzle to arrive at the same number.
    /// </para>
    /// </summary>
    /// <param name="measured">
    /// A solve of these clues the caller has just run, for a caller that has one. The memo is
    /// consulted when this is null, which is how the builder's <b>Check</b> reaches here; a
    /// generating run hands its measurement over directly instead, because several of its workers
    /// measure at once and the memo remembers only the last few.
    /// </param>
    /// <param name="sourceName">Who made it: a person in the builder, or a generator.</param>
    /// <param name="sourceRef">Which run produced it, for one that came out of a generator.</param>
    /// <exception cref="KeyNotFoundException">No such collection, or no type for that geometry.</exception>
    /// <exception cref="InvalidOperationException">The collection belongs to an importer.</exception>
    /// <exception cref="ArgumentException">The values do not fit the geometry.</exception>
    public async Task<PuzzleSummaryDto> SavePuzzleAsync(
        string collectionId,
        SavePuzzleRequestDto request,
        Measurement? measured = null,
        string sourceName = PuzzleWriter.UserSourceName,
        string? sourceRef = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureWritableCollectionAsync(collectionId, cancellationToken);

        // Built through the same path every other caller uses, so a value string that does not fit
        // its geometry is rejected here rather than stored and found later. What gets stored is what
        // the engine made of it rather than what arrived: an empty string is a legal way to ask for
        // an empty puzzle, and storing that verbatim would put a zero-length clue string against an
        // 81-cell geometry — exactly the shape the importer rejects.
        var sudoku = puzzles.Create(request.GeometryId, request.Values, request.Name);
        string clues = sudoku.AsString(PuzzleMapper.BlankChar);

        var type = await RequireTypeForGeometryAsync(request.GeometryId, cancellationToken);

        var (puzzle, _) = await _writer.StoreAsync(
            type.Id,
            clues,
            solution: null,
            sourceRef: sourceRef,
            collectionId: collectionId,
            collectionName: null,
            sourceName: sourceName,
            name: string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim(),
            cancellationToken: cancellationToken);

        return new PuzzleSummaryDto(
            Id: puzzle.PublicId,
            Name: puzzle.Name,
            PuzzleTypeId: puzzle.PuzzleTypeId,
            GeometryId: request.GeometryId,
            GivenCount: puzzle.GivenCount,
            SourceDifficulty: puzzle.SourceDifficulty,
            Rating: await KeepMeasuredRatingAsync(puzzle, request.GeometryId, clues, measured, cancellationToken),
            Label: puzzle.Label,
            CreatedAt: puzzle.CreatedAt);
    }

    /// <summary>
    /// The puzzle type a puzzle on this geometry would be stored against.
    /// <para>
    /// Public because a caller that is about to store a great many of them — a generating run —
    /// wants to know before it starts that there is somewhere to put them, rather than finding out
    /// on the first one after a minute of searching.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">The catalogue has no type built on that geometry.</exception>
    public async Task<PuzzleType> RequireTypeForGeometryAsync(
        string geometryId,
        CancellationToken cancellationToken = default) =>
        await _writer.FindTypeForGeometryAsync(geometryId, cancellationToken)
            ?? throw new KeyNotFoundException(
                $"The catalogue has no puzzle type built on geometry '{geometryId}'.");

    /// <summary>
    /// Names a stored puzzle, or clears the name it has.
    /// <para>
    /// Allowed on any puzzle, including one an importer owns — which is the whole reason the label
    /// is a column of its own rather than a use of <c>Puzzle.Name</c>. Name is what the corpus
    /// called it and the next import writes it again; nothing but a person writes this, so there is
    /// nothing to undo it. That is the same argument that refuses a rename of an importer's
    /// collection, followed to its other conclusion.
    /// </para>
    /// <para>
    /// The label is not part of the content hash, so naming a puzzle leaves it the same puzzle: the
    /// same id, the same url, the same ratings, and the same row if it is saved again.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such puzzle.</exception>
    /// <exception cref="ArgumentException">The label is longer than the column allows.</exception>
    public async Task<PuzzleSummaryDto> SetLabelAsync(
        string publicId,
        PuzzleLabelRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var puzzle = await context.Puzzles
            .Include(p => p.Ratings)
            .FirstOrDefaultAsync(p => p.PublicId == publicId, cancellationToken)
            ?? throw new KeyNotFoundException($"No puzzle '{publicId}'.");

        string? label = request.Label?.Trim();

        // Blank and absent are the same thing said two ways, and a label of spaces would be a
        // puzzle that looks unnamed everywhere while still counting as named.
        if (label is { Length: 0 })
            label = null;

        if (label is { Length: > MaxLabelLength })
            throw new ArgumentException(
                $"A label may be at most {MaxLabelLength} characters, and that one is {label.Length}.");

        puzzle.Label = label;
        puzzle.UpdatedAt = DateTimeOffset.UtcNow;

        await context.SaveChangesAsync(cancellationToken);

        string geometryId = await context.PuzzleTypes
            .Where(t => t.Id == puzzle.PuzzleTypeId)
            .Select(t => t.GeometryId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException($"Puzzle type '{puzzle.PuzzleTypeId}' is not in the catalogue.");

        string catalogueHash = TechniqueMapper.CatalogueHash();
        var rating = puzzle.Ratings.FirstOrDefault(r => r.CatalogueHash == catalogueHash)
                     ?? puzzle.Ratings.OrderByDescending(r => r.RatedAt).FirstOrDefault();

        return new PuzzleSummaryDto(
            Id: puzzle.PublicId,
            Name: puzzle.Name,
            PuzzleTypeId: puzzle.PuzzleTypeId,
            GeometryId: geometryId,
            GivenCount: puzzle.GivenCount,
            SourceDifficulty: puzzle.SourceDifficulty,
            Rating: rating is null ? null : PuzzleMapper.ToRating(rating, catalogueHash),
            Label: puzzle.Label,
            CreatedAt: puzzle.CreatedAt);
    }

    /// <summary>
    /// Deletes a stored puzzle, and everything the store knows about it: its ratings, its
    /// constraints and its membership of every collection. The schema cascades all three.
    /// <para>
    /// Refused for a puzzle an importer owns, which is the same argument that stops one of its
    /// collections being renamed: the next import would put the row straight back, so the delete
    /// would look like it had failed rather than like it had been undone. What a person made in the
    /// builder is theirs to remove.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such puzzle.</exception>
    /// <exception cref="InvalidOperationException">
    /// The puzzle is in a collection an importer owns.
    /// </exception>
    public async Task DeletePuzzleAsync(string publicId, CancellationToken cancellationToken = default)
    {
        var puzzle = await context.Puzzles
            .FirstOrDefaultAsync(p => p.PublicId == publicId, cancellationToken)
            ?? throw new KeyNotFoundException($"No puzzle '{publicId}'.");

        string? imported = await context.CollectionPuzzles
            .Where(cp => cp.PuzzleId == puzzle.Id && cp.Collection != null && !cp.Collection.Editable)
            .Select(cp => cp.Collection!.Name)
            .FirstOrDefaultAsync(cancellationToken);

        if (imported is not null)
            throw new InvalidOperationException(
                $"'{publicId}' is in '{imported}', which belongs to an importer, so it cannot be " +
                "deleted here — the next import would put it back. Only puzzles made in this " +
                "installation can be removed.");

        context.Puzzles.Remove(puzzle);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Runs the human solver over a stored puzzle and keeps what it found.
    /// <para>
    /// The measurement is the same one <c>multisudoku rate</c> makes, written against the same
    /// technique catalogue, so a puzzle rated here leaves the rating queue and shows its difficulty
    /// in every listing.
    /// </para>
    /// <para>
    /// <b>Slow.</b> A 9x9 is tens of milliseconds; a 5-cross is seconds to half a minute. Callers
    /// that a person is waiting on should go through <see cref="AnalysisJobQueue"/>.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such puzzle.</exception>
    public async Task<AnalysisResultDto> RatePuzzleAsync(
        string publicId,
        SolverStrategyLevel level = SolverStrategyLevel.Expert,
        bool includeBacktracking = true,
        CancellationToken cancellationToken = default)
    {
        var puzzle = await _repository.FindAsync(publicId, cancellationToken)
            ?? throw new KeyNotFoundException($"No puzzle '{publicId}'.");

        string geometryId = await context.PuzzleTypes
            .Where(t => t.Id == puzzle.PuzzleTypeId)
            .Select(t => t.GeometryId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException($"Puzzle type '{puzzle.PuzzleTypeId}' is not in the catalogue.");

        var sudoku = puzzles.Create(geometryId, puzzle.Givens, puzzle.Name ?? puzzle.PublicId);
        var givens = sudoku.Cells.Where(c => !c.Empty).Select(c => c.Id).ToHashSet();
        // Stored does not mean proper — a puzzle saved from the builder was never required to be —
        // so the uniqueness techniques wait until a count has said so. See PuzzleService.Analyze.
        var strategy = new HumanStrategy(level, includeBacktracking,
                                         assumeUnique: puzzles.HasOneSolution(geometryId, sudoku));

        var clock = Stopwatch.StartNew();
        sudoku.Apply(strategy);
        double elapsed = clock.Elapsed.TotalMilliseconds;

        await _writer.SaveRatingAsync(
            puzzle, strategy, sudoku.SolutionState, elapsed,
            TechniqueMapper.CatalogueHash(), cancellationToken);

        return new AnalysisResultDto(
            Puzzle: PuzzleMapper.ToDto(sudoku, geometryId, givens),
            Difficulty: PuzzleMapper.ToDifficulty(strategy, sudoku.SolutionState),
            Path: PuzzleMapper.ToSteps(strategy.Path),
            ElapsedMs: elapsed);
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// Writes a measurement this process already made against the puzzle that has just been stored,
    /// and reports whatever rating it ends up carrying.
    /// <para>
    /// The measurement goes through <c>PuzzleWriter.SaveRatingAsync</c> like every other, so a
    /// rating that arrived this way is indistinguishable from one <c>multisudoku rate</c> wrote —
    /// which it should be, since it is the same solve by the same engine against the same catalogue.
    /// </para>
    /// <para>
    /// The read afterwards is not the write echoed back: saving a grid that is already in the store
    /// finds the rating it already had, and nothing may have been measured of this one at all.
    /// </para>
    /// </summary>
    private async Task<RatingDto?> KeepMeasuredRatingAsync(
        Puzzle puzzle,
        string geometryId,
        string clues,
        Measurement? handedOver,
        CancellationToken cancellationToken)
    {
        string catalogueHash = TechniqueMapper.CatalogueHash();

        if ((handedOver ?? measurements?.Recall(geometryId, clues)) is { } measured)
            await _writer.SaveRatingAsync(
                puzzle, measured.Strategy, measured.State, measured.ElapsedMs, catalogueHash,
                cancellationToken);

        // The current catalogue's rating if there is one, else the most recent, which
        // PuzzleMapper.ToRating will report as stale — the same rule the listing follows. Ordered in
        // memory because a puzzle has one rating per catalogue it has been measured against, and
        // SQLite cannot sort a DateTimeOffset anyway.
        var ratings = await context.Ratings
            .Where(r => r.PuzzleId == puzzle.Id)
            .ToListAsync(cancellationToken);

        var rating = ratings.FirstOrDefault(r => r.CatalogueHash == catalogueHash)
                     ?? ratings.OrderByDescending(r => r.RatedAt).FirstOrDefault();

        return rating is null ? null : PuzzleMapper.ToRating(rating, catalogueHash);
    }

    /// <summary>
    /// Establishes that puzzles may be saved into this collection, creating the default user
    /// collection on first use rather than making the caller do it.
    /// <para>
    /// Public because saving is not the only thing that needs the answer: a run that is about to
    /// make a hundred puzzles wants to be told that they have nowhere to go before it spends an
    /// hour making them, not on the first store.
    /// </para>
    /// </summary>
    /// <exception cref="KeyNotFoundException">No such collection.</exception>
    /// <exception cref="InvalidOperationException">The collection belongs to an importer.</exception>
    public async Task EnsureWritableCollectionAsync(string collectionId, CancellationToken cancellationToken = default)
    {
        var collection = await context.Collections
            .FirstOrDefaultAsync(c => c.Id == collectionId, cancellationToken);

        if (collection is null)
        {
            if (collectionId != DefaultUserCollectionId)
                throw new KeyNotFoundException($"No collection '{collectionId}'.");

            context.Collections.Add(new Collection
            {
                Id = DefaultUserCollectionId,
                Name = "My puzzles",
                Description = "Puzzles made in the builder",
                Editable = true,
                SortOrder = 800,
                CreatedAt = DateTimeOffset.UtcNow
            });

            await context.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!collection.Editable)
            throw new InvalidOperationException(
                $"'{collection.Name}' belongs to an importer, so puzzles cannot be saved into it. " +
                "Make a collection of your own.");
    }

    private async Task<Collection> RequireEditableAsync(string id, CancellationToken cancellationToken)
    {
        var collection = await context.Collections.FirstOrDefaultAsync(c => c.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException($"No collection '{id}'.");

        if (!collection.Editable)
            throw new InvalidOperationException(
                $"'{collection.Name}' belongs to an importer and cannot be changed here.");

        return collection;
    }

    private static string RequireName(string name)
    {
        string trimmed = (name ?? "").Trim();

        return trimmed.Length > 0
            ? trimmed
            : throw new ArgumentException("A collection needs a name.");
    }

    #endregion
}
