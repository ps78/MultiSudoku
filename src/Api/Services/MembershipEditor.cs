using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Entities;
using SudokuLib.Data.Repositories;

namespace SudokuLib.Api.Services;

/// <summary>
/// Moving puzzles from one collection to another.
/// <para>
/// <b>A collection is not a folder, and that decides what "move" can mean here.</b> Membership is a
/// many-to-many relationship, so a puzzle sits in the corpus it was imported from <i>and</i> in
/// whatever curated sets it has earned its way into. Moving is therefore two edits to the
/// membership table rather than one edit to the puzzle: add a row for the target, drop the one for
/// the source. Copying is the first half on its own, and it is a real operation rather than a
/// lesser one — the puzzle is in both places, and it is the same puzzle, with the same id, url,
/// label and ratings in both.
/// </para>
/// <para>
/// <b>Out of an importer's collection you can only copy.</b> Its membership is a consequence of what
/// was imported, so a row taken out of one would be put straight back by the next import — and a
/// move that silently comes undone a week later is worse than one that was refused. The target is
/// the other way round: it has to be editable, for the same reason a puzzle cannot be saved into an
/// importer's collection.
/// </para>
/// <para>
/// Nothing here writes to <see cref="Puzzle"/> at all, so a move changes no puzzle's identity,
/// rating, label or url. It is the filing, not the thing filed.
/// </para>
/// </summary>
public class MembershipEditor(PuzzleDbContext context, PuzzleLibrary library, LibraryEditor editor)
{
    #region Fields

    /// <summary>
    /// Most puzzles one call will move. The same argument as <see cref="LabelEditor.MaxBulk"/>: the
    /// collections an importer owns have three million rows in them, and they sit one click away
    /// from the ones somebody made by hand.
    /// </summary>
    public const int MaxBulk = 2000;

    /// <summary>
    /// How many ids to put in one <c>IN (…)</c>. SQLite has a ceiling on parameters per statement,
    /// and <see cref="MaxBulk"/> is comfortably over it.
    /// </summary>
    private const int _chunk = 500;

    private readonly PuzzleRepository _repository = new(context);

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Moves the puzzles a request picks out of one collection into another, or copies them there.
    /// </summary>
    /// <param name="toCollectionId">Where they are going. Must be a collection the user owns.</param>
    /// <exception cref="KeyNotFoundException">
    /// No such collection either end, or one of the named puzzles is not in the source.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Neither a list nor a filter was given, or both were, or the filter is not one that can be
    /// asked.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The target belongs to an importer, the source does and this is a move, the two are the same
    /// collection, or more than <see cref="MaxBulk"/> puzzles matched.
    /// </exception>
    public async Task<MovePuzzlesResultDto> MoveAsync(
        string toCollectionId,
        MovePuzzlesRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (request.From == toCollectionId)
            throw new InvalidOperationException("Those puzzles are in that collection already.");

        // The same rule saving a puzzle follows, including making the builder's own collection on
        // first use — so "move these into My puzzles" works on a store where nothing has been saved
        // yet rather than reporting a collection that is about to exist.
        await editor.EnsureWritableCollectionAsync(toCollectionId, cancellationToken);

        var source = await context.Collections
            .FirstOrDefaultAsync(c => c.Id == request.From, cancellationToken)
            ?? throw new KeyNotFoundException($"No collection '{request.From}'.");

        if (!request.Copy && !source.Editable)
        {
            throw new InvalidOperationException(
                $"'{source.Name}' belongs to an importer, so puzzles cannot be taken out of it — " +
                "the next import would put them straight back. Copy them instead: a puzzle can be " +
                "in both collections at once, and it is the same puzzle in each.");
        }

        var puzzleIds = await ResolveAsync(request, cancellationToken);

        if (puzzleIds.Count == 0)
            return new MovePuzzlesResultDto(0, 0, 0, request.Copy);

        int added = await AddAsync(toCollectionId, puzzleIds, cancellationToken);
        int removed = request.Copy ? 0 : await RemoveAsync(request.From, puzzleIds, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        return new MovePuzzlesResultDto(puzzleIds.Count, added, removed, request.Copy);
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// Which puzzles the request is about, as surrogate keys — either the ones it named or the ones
    /// its filter matches, and in both cases only those actually in the source collection.
    /// </summary>
    private async Task<IReadOnlyList<int>> ResolveAsync(
        MovePuzzlesRequestDto request,
        CancellationToken cancellationToken)
    {
        bool named = request.PuzzleIds is { Count: > 0 };

        if (named == (request.Matching is not null))
        {
            throw new ArgumentException(
                "Say either which puzzles to move or what filter they match, not both and not " +
                "neither.");
        }

        var ids = named
            ? await NamedAsync(request.From, request.PuzzleIds!, cancellationToken)
            : await MatchingAsync(request.From, request.Matching!, cancellationToken);

        if (ids.Count > MaxBulk)
            throw new InvalidOperationException(
                $"That would move more than {MaxBulk} puzzles at once, which is more than this is " +
                "meant for. Narrow the filter and do it in bands.");

        return ids;
    }

    /// <summary>
    /// The named puzzles, as keys. Refuses rather than skipping when one of them is not in the
    /// source collection: a caller naming ids has a particular set in mind, and quietly moving
    /// four of the five it asked for is the kind of answer nobody checks.
    /// </summary>
    /// <exception cref="KeyNotFoundException">One of the ids is not in the source collection.</exception>
    private async Task<IReadOnlyList<int>> NamedAsync(
        string fromCollectionId,
        IReadOnlyList<string> publicIds,
        CancellationToken cancellationToken)
    {
        var wanted = publicIds.Distinct().ToList();

        if (wanted.Count > MaxBulk)
            throw new InvalidOperationException(
                $"That is more than {MaxBulk} puzzles, which is more than this is meant for.");

        var found = new Dictionary<string, int>();

        foreach (var batch in Batches(wanted))
        {
            // Driven from the membership table rather than testing each puzzle, the same way
            // PuzzleRepository.Filter does it: written as "puzzles where a membership exists" it
            // becomes an EXISTS per row, and the source collection may hold three million of them.
            var rows = await context.CollectionPuzzles
                .Where(cp => cp.CollectionId == fromCollectionId)
                .Join(context.Puzzles, cp => cp.PuzzleId, p => p.Id, (_, puzzle) => puzzle)
                .Where(p => batch.Contains(p.PublicId))
                .Select(p => new { p.PublicId, p.Id })
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
                found[row.PublicId] = row.Id;
        }

        var missing = wanted.Where(id => !found.ContainsKey(id)).ToList();
        if (missing.Count > 0)
            throw new KeyNotFoundException(
                $"Not in '{fromCollectionId}': {string.Join(", ", missing.Take(5))}" +
                (missing.Count > 5 ? $" and {missing.Count - 5} more." : "."));

        return [.. wanted.Select(id => found[id])];
    }

    /// <summary>
    /// The puzzles a filter matches inside the source collection, as keys. Translated by the reader
    /// so that <c>difficulty=expert</c> means here what it means in the listing these were picked
    /// out of; the filter's own collection and paging are overridden, because this is a whole match
    /// set scoped to one collection rather than a page of an arbitrary one.
    /// </summary>
    private async Task<IReadOnlyList<int>> MatchingAsync(
        string fromCollectionId,
        PuzzleFilterDto filter,
        CancellationToken cancellationToken)
    {
        var query = library.ToQuery(filter with { CollectionId = fromCollectionId }) with
        {
            Skip = 0,
            // one over the cap, so a set that exactly fills it is told from one that overruns it
            Take = MaxBulk + 1
        };

        var puzzles = await _repository.ListPlainAsync(query, cancellationToken);

        return [.. puzzles.Select(p => p.Id)];
    }

    /// <summary>
    /// Adds the memberships the target does not already have, and says how many that was. Asked
    /// rather than assumed because a puzzle already in both places is not an error and must not
    /// become a duplicate row.
    /// </summary>
    private async Task<int> AddAsync(
        string toCollectionId,
        IReadOnlyList<int> puzzleIds,
        CancellationToken cancellationToken)
    {
        var already = new HashSet<int>();

        foreach (var batch in Batches(puzzleIds))
        {
            var held = await context.CollectionPuzzles
                .Where(cp => cp.CollectionId == toCollectionId && batch.Contains(cp.PuzzleId))
                .Select(cp => cp.PuzzleId)
                .ToListAsync(cancellationToken);

            already.UnionWith(held);
        }

        var fresh = puzzleIds.Where(id => !already.Contains(id)).ToList();

        // Ordinal stays null, the same as a puzzle saved from the builder. It is the position a
        // source corpus had, and a puzzle filed here by hand was never in one.
        context.CollectionPuzzles.AddRange(fresh.Select(id => new CollectionPuzzle
        {
            CollectionId = toCollectionId,
            PuzzleId = id
        }));

        return fresh.Count;
    }

    /// <summary>Drops the source memberships, and says how many there were.</summary>
    private async Task<int> RemoveAsync(
        string fromCollectionId,
        IReadOnlyList<int> puzzleIds,
        CancellationToken cancellationToken)
    {
        int removed = 0;

        foreach (var batch in Batches(puzzleIds))
        {
            var rows = await context.CollectionPuzzles
                .Where(cp => cp.CollectionId == fromCollectionId && batch.Contains(cp.PuzzleId))
                .ToListAsync(cancellationToken);

            context.CollectionPuzzles.RemoveRange(rows);
            removed += rows.Count;
        }

        return removed;
    }

    /// <summary>
    /// The ids in batches small enough for one <c>IN (…)</c>. A list at the cap is four of these,
    /// which is four round trips against a limit that would otherwise be an exception from the
    /// driver rather than anything this code could explain.
    /// </summary>
    private static IEnumerable<List<T>> Batches<T>(IReadOnlyList<T> ids)
    {
        for (int i = 0; i < ids.Count; i += _chunk)
            yield return [.. ids.Skip(i).Take(_chunk)];
    }

    #endregion
}
