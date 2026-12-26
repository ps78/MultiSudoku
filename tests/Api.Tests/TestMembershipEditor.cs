using SudokuLib.Data;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Moving puzzles from one collection to another.
/// <para>
/// A collection is not a folder — membership is many-to-many — so what is worth pinning is that a
/// move is two edits to the membership table and none to the puzzle: the same id, the same label,
/// the same ratings, in whichever collection it ends up in. And that the one asymmetry holds:
/// puzzles can be copied out of an importer's collection but not taken out of it, because the next
/// import would put them straight back.
/// </para>
/// </summary>
public class TestMembershipEditor : IDisposable
{
    #region Fields

    /// <summary>A 9x9 that falls to singles. These tests are about memberships, not solving.</summary>
    private const string _easy =
        "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

    private const string _source = "drafts";
    private const string _target = "keepers";
    private const string _imported = "imported";

    private readonly string _path;
    private readonly PuzzleDbContext _context;
    private readonly LibraryEditor _editor;
    private readonly LabelEditor _labels;
    private readonly MembershipEditor _members;
    private readonly PuzzleLibrary _library;

    public TestMembershipEditor()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-members-{Guid.NewGuid():N}.db");

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        var catalog = new GeometryCatalog();

        _editor = new LibraryEditor(_context, new PuzzleService(catalog, new SolverPool(catalog)));
        _library = new PuzzleLibrary(_context, catalog);
        _labels = new LabelEditor(_context, _library);
        _members = new MembershipEditor(_context, _library, _editor);

        _editor.CreateCollectionAsync(new CollectionRequestDto("Drafts")).GetAwaiter().GetResult();
        _editor.CreateCollectionAsync(new CollectionRequestDto("Keepers")).GetAwaiter().GetResult();

        _context.Collections.Add(new Data.Entities.Collection
        {
            Id = _imported,
            Name = "Imported",
            Editable = false,
            CreatedAt = DateTimeOffset.UtcNow
        });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Dispose();
        PuzzleDatabase.ReleaseConnections(_path);

        foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (IOException)
            {
                // a leaked handle should not fail a test run
            }
        }
    }

    #endregion
    #region Moving

    [Fact]
    public async Task TestTheNamedPuzzlesLeaveOneCollectionAndArriveInTheOther()
    {
        var ids = await StoreAsync(_source, 3);

        var moved = await _members.MoveAsync(
            _target, new MovePuzzlesRequestDto(_source, PuzzleIds: [ids[0], ids[2]]));

        moved.Matched.Should().Be(2);
        moved.Added.Should().Be(2);
        moved.Removed.Should().Be(2);
        moved.Copied.Should().BeFalse();

        (await InAsync(_source)).Should().Equal(ids[1]);
        (await InAsync(_target)).Should().BeEquivalentTo([ids[0], ids[2]]);
    }

    [Fact]
    public async Task TestAMoveChangesNothingAboutThePuzzleItself()
    {
        // The whole point of membership being its own table: this is the filing, not the thing
        // filed. A move that re-saved the puzzle would give it a new row, and a link to it would
        // stop meaning the same puzzle.
        var ids = await StoreAsync(_source, 1);
        await _labels.ApplySeriesAsync(_source, new LabelSeriesRequestDto("daily", new DateOnly(2026, 4, 1)));

        var before = await _library.FindAsync(ids[0]);

        await _members.MoveAsync(_target, new MovePuzzlesRequestDto(_source, PuzzleIds: [ids[0]]));

        var after = await _library.FindAsync(ids[0]);

        after.Should().NotBeNull();
        after!.Id.Should().Be(before!.Id);
        after.Label.Should().Be("2026-04-01");
        after.Values.Should().Be(before.Values);
    }

    [Fact]
    public async Task TestEverythingAFilterMatchesCanBeMovedAtOnce()
    {
        // The other way somebody asks for this: not "these five" but "everything I am looking at".
        var ids = await StoreAsync(_source, 3);

        var moved = await _members.MoveAsync(
            _target,
            new MovePuzzlesRequestDto(_source, Matching: new PuzzleFilterDto(GeometryId: "standard-9x9")));

        moved.Matched.Should().Be(3);
        (await InAsync(_source)).Should().BeEmpty();
        (await InAsync(_target)).Should().BeEquivalentTo(ids);
    }

    [Fact]
    public async Task TestAFilterThatReachesNothingMovesNothing()
    {
        await StoreAsync(_source, 2);

        var moved = await _members.MoveAsync(
            _target,
            new MovePuzzlesRequestDto(_source, Matching: new PuzzleFilterDto(GeometryId: "standard-4x4")));

        moved.Matched.Should().Be(0);
        (await InAsync(_source)).Should().HaveCount(2);
        (await InAsync(_target)).Should().BeEmpty();
    }

    [Fact]
    public async Task TestAPuzzleAlreadyInBothPlacesIsNotASecondRow()
    {
        // Not an error and not a duplicate: it leaves the source and the target holds the one
        // membership it already had, which is why Added is lower than Matched rather than equal.
        var ids = await StoreAsync(_source, 2);
        await _members.MoveAsync(_target, new MovePuzzlesRequestDto(_source, PuzzleIds: [ids[0]], Copy: true));

        var moved = await _members.MoveAsync(_target, new MovePuzzlesRequestDto(_source, PuzzleIds: ids));

        moved.Matched.Should().Be(2);
        moved.Added.Should().Be(1, "one of them was in the target already");
        moved.Removed.Should().Be(2);

        (await InAsync(_source)).Should().BeEmpty();
        (await InAsync(_target)).Should().BeEquivalentTo(ids);
    }

    #endregion
    #region Copying

    [Fact]
    public async Task TestACopyLeavesThemWhereTheyWere()
    {
        var ids = await StoreAsync(_source, 2);

        var copied = await _members.MoveAsync(
            _target, new MovePuzzlesRequestDto(_source, PuzzleIds: ids, Copy: true));

        copied.Added.Should().Be(2);
        copied.Removed.Should().Be(0);
        copied.Copied.Should().BeTrue();

        (await InAsync(_source)).Should().BeEquivalentTo(ids);
        (await InAsync(_target)).Should().BeEquivalentTo(ids);
    }

    [Fact]
    public async Task TestAPuzzleCanBeCopiedOutOfAnImportersCollection()
    {
        // The useful half of the asymmetry: a puzzle from a corpus can be filed into a set of your
        // own, because nothing about the corpus changes when it is.
        var ids = await StoreAsync(_source, 1);
        await AddToImportedAsync(ids[0]);

        var copied = await _members.MoveAsync(
            _target, new MovePuzzlesRequestDto(_imported, PuzzleIds: ids, Copy: true));

        copied.Added.Should().Be(1);
        (await InAsync(_imported)).Should().BeEquivalentTo(ids);
        (await InAsync(_target)).Should().BeEquivalentTo(ids);
    }

    [Fact]
    public async Task TestAPuzzleCannotBeTakenOutOfAnImportersCollection()
    {
        // and the other half: the next import would put the membership straight back, so a move
        // that looked like it worked would come undone later
        var ids = await StoreAsync(_source, 1);
        await AddToImportedAsync(ids[0]);

        var move = () => _members.MoveAsync(_target, new MovePuzzlesRequestDto(_imported, PuzzleIds: ids));

        (await move.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*Copy them instead*");

        (await InAsync(_imported)).Should().BeEquivalentTo(ids);
    }

    #endregion
    #region Refusals

    [Fact]
    public async Task TestPuzzlesCannotBeMovedIntoAnImportersCollection()
    {
        var ids = await StoreAsync(_source, 1);

        var move = () => _members.MoveAsync(_imported, new MovePuzzlesRequestDto(_source, PuzzleIds: ids));

        await move.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestMovingACollectionIntoItselfIsRefused()
    {
        var ids = await StoreAsync(_source, 1);

        var move = () => _members.MoveAsync(_source, new MovePuzzlesRequestDto(_source, PuzzleIds: ids));

        await move.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task TestAPuzzleThatIsNotInTheSourceIsSaidToBeMissing()
    {
        // rather than moved anyway: a caller naming ids has a particular set in mind, and quietly
        // adding some unrelated puzzle to the target is the kind of answer nobody checks
        var ids = await StoreAsync(_source, 1);
        await _members.MoveAsync(_target, new MovePuzzlesRequestDto(_source, PuzzleIds: ids));

        var again = () => _members.MoveAsync(_target, new MovePuzzlesRequestDto(_source, PuzzleIds: ids));

        await again.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestACollectionThatIsNotThereIsSaidToBeMissing()
    {
        var move = () => _members.MoveAsync(
            _target, new MovePuzzlesRequestDto("no-such-collection", PuzzleIds: ["whatever"]));

        await move.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TestSayingBothOrNeitherOfTheTwoWaysIsRefused(bool both)
    {
        var ids = await StoreAsync(_source, 1);

        var request = both
            ? new MovePuzzlesRequestDto(_source, PuzzleIds: ids, Matching: new PuzzleFilterDto())
            : new MovePuzzlesRequestDto(_source);

        var move = () => _members.MoveAsync(_target, request);

        await move.Should().ThrowAsync<ArgumentException>();
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// <paramref name="count"/> distinct 9x9s in one collection. Distinct because identity is the
    /// content, so storing the same grid twice is one row.
    /// </summary>
    private async Task<IReadOnlyList<string>> StoreAsync(string collectionId, int count)
    {
        var ids = new List<string>();

        // The positions that hold a clue. Blanking the i-th of those is what makes each puzzle a
        // different grid; blanking the i-th *character* does not, because most of them are already
        // blank and two such "changes" produce the same grid — which is one row, not two.
        int[] givens = [.. Enumerable.Range(0, _easy.Length).Where(i => _easy[i] != '0')];

        for (int i = 0; i < count; i++)
        {
            string values = _easy.Remove(givens[i], 1).Insert(givens[i], "0");

            var saved = await _editor.SavePuzzleAsync(
                collectionId, new SavePuzzleRequestDto("standard-9x9", values));

            ids.Add(saved.Id);
        }

        return ids;
    }

    /// <summary>Puts an existing puzzle in the importer's collection, which the editor will not do.</summary>
    private async Task AddToImportedAsync(string publicId)
    {
        var puzzle = _context.Puzzles.Single(p => p.PublicId == publicId);

        _context.CollectionPuzzles.Add(new Data.Entities.CollectionPuzzle
        {
            CollectionId = _imported,
            PuzzleId = puzzle.Id
        });

        await _context.SaveChangesAsync();
    }

    /// <summary>The public ids in a collection, in stored order.</summary>
    private async Task<IReadOnlyList<string>> InAsync(string collectionId)
    {
        var page = await _library.ListAsync(new PuzzleFilterDto(CollectionId: collectionId, Sort: "id"));

        return [.. page.Puzzles.Select(p => p.Id)];
    }

    #endregion
}
