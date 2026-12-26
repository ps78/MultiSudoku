using Microsoft.EntityFrameworkCore;
using SudokuLib.Data;
using SudokuLib.Data.Seed;

namespace SudokuLib.Api.Tests;

/// <summary>
/// Composing a shape out of several grids, storing it, and taking it away again.
/// <para>
/// The point of the whole feature is that a shape becomes available without a deploy, so most of
/// these check the two halves of that together: a row in the store, and a geometry the running
/// catalogue will hand out.
/// </para>
/// </summary>
public class TestGeometryEditor : IDisposable
{
    #region Fields

    private readonly string _path;
    private readonly PuzzleDbContext _context;
    private readonly GeometryCatalog _catalog = new();
    private readonly GeometryEditor _editor;

    /// <summary>Two 4x4 grids meeting corner to corner, sharing one 2x2 block.</summary>
    private static ComposedShapeRequestDto TwoBySix(string name = "Twin four") => new(
        Name: name,
        BlockSize: new PointDto(2, 2),
        Origins: [new PointDto(0, 0), new PointDto(2, 2)]);

    public TestGeometryEditor()
    {
        _path = Path.Combine(Path.GetTempPath(), $"multisudoku-shapes-{Guid.NewGuid():N}.db");

        _context = PuzzleDatabase.Open(_path);
        PuzzleDatabase.Migrate(_context);
        CatalogueSeed.ApplyAsync(_context).GetAwaiter().GetResult();

        _editor = new GeometryEditor(_context, _catalog);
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
    #region Composing

    [Fact]
    public async Task TestAComposedShapeIsStoredAndBecomesSelectable()
    {
        var summary = await _editor.ComposeAsync(TwoBySix());

        summary.Id.Should().Be("composed-twin-four");
        summary.Name.Should().Be("Twin four", "the name a person gave it is not a description of a shape");
        summary.Kind.Should().Be(GeometryFactory.ComposedKind);
        summary.Size.Should().Be(4);
        summary.GridCount.Should().Be(2);
        summary.CellCount.Should().Be(28, "16 + 16 cells, of which 4 are shared");
        summary.Extent.Should().Be(new PointDto(6, 6));

        // the catalogue is what the builder's picker reads, and it must not need a restart
        _catalog.Contains("composed-twin-four").Should().BeTrue();
        _catalog.Ids.Should().Contain("composed-twin-four");
        _catalog.GetGeometry("composed-twin-four").Cells.Should().HaveCount(28);

        var stored = await _context.Geometries.FirstAsync(g => g.Id == "composed-twin-four");
        stored.Kind.Should().Be(GeometryFactory.ComposedKind);
        stored.CellCount.Should().Be(28);
        stored.StructureHash.Should().NotBeEmpty();
    }

    [Fact]
    public async Task TestAShapeGetsAPuzzleTypeSoPuzzlesCanBeSavedOnIt()
    {
        await _editor.ComposeAsync(TwoBySix());

        // saving a puzzle needs a type over the geometry; without one the shape would be selectable
        // and then refuse to keep anything laid out on it
        var type = await new PuzzleWriter(_context).FindTypeForGeometryAsync("composed-twin-four");

        type.Should().NotBeNull();
        type!.GeometryId.Should().Be("composed-twin-four");
        type.Solvable.Should().BeTrue();
    }

    [Fact]
    public async Task TestAShapeIsMovedToTheCornerAndReadInReadingOrder()
    {
        // the same figure as TwoBySix, dragged three blocks down the sheet and entered bottom-first
        var summary = await _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "Drifted",
            BlockSize: new PointDto(2, 2),
            Origins: [new PointDto(8, 8), new PointDto(6, 6)]));

        summary.Extent.Should().Be(new PointDto(6, 6), "where it sat on the sheet is not its shape");

        var stored = await _context.Geometries.FirstAsync(g => g.Id == "composed-drifted");
        GeometryFactory.Origins(stored).Should().Equal([new RowCol(0, 0), new RowCol(2, 2)]);
    }

    [Fact]
    public async Task TestTheSameFigureUnderAnotherNameIsRefused()
    {
        await _editor.ComposeAsync(TwoBySix());

        var again = () => _editor.ComposeAsync(TwoBySix("Something else"));

        await again.Should().ThrowAsync<InvalidOperationException>().WithMessage("*same figure*");
    }

    [Fact]
    public async Task TestTheSameNameTwiceIsRefused()
    {
        await _editor.ComposeAsync(TwoBySix());

        // a different figure, so it is the id that collides rather than the shape
        var again = () => _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "Twin four",
            BlockSize: new PointDto(2, 2),
            Origins: [new PointDto(0, 0), new PointDto(0, 2)]));

        await again.Should().ThrowAsync<InvalidOperationException>().WithMessage("*already exists*");
    }

    [Fact]
    public async Task TestGridsThatDoNotAllTouchAreRefused()
    {
        var compose = () => _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "Two puzzles on one sheet",
            BlockSize: new PointDto(3, 3),
            Origins: [new PointDto(0, 0), new PointDto(0, 9)]));

        await compose.Should().ThrowAsync<ArgumentException>().WithMessage("*do not all touch*");
    }

    [Fact]
    public async Task TestAGridOffTheBlockLatticeIsRefused()
    {
        var compose = () => _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "Nudged",
            BlockSize: new PointDto(3, 3),
            Origins: [new PointDto(0, 0), new PointDto(6, 7)]));

        await compose.Should().ThrowAsync<ArgumentException>().WithMessage("*whole number of 3x3 blocks*");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public async Task TestTooFewOrTooManyGridsAreRefused(int grids)
    {
        // in a row along the top, each sharing a block with the one before it
        var origins = Enumerable.Range(0, grids).Select(i => new PointDto(0, i * 6)).ToList();

        var compose = () => _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "Row of grids", BlockSize: new PointDto(3, 3), Origins: origins));

        await compose.Should().ThrowAsync<ArgumentException>().WithMessage("*between 1 and 10 grids*");
    }

    /// <summary>
    /// A single grid is a shape like any other. The editor offers block shapes up to 5x5 and the
    /// built-in list stops at 16x16, so this is the only way to reach a 25x25 at all.
    /// </summary>
    [Fact]
    public async Task TestASingleGridIsAShape()
    {
        var summary = await _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "Giant",
            BlockSize: new PointDto(5, 5),
            Origins: [new PointDto(0, 0)]));

        summary.GridCount.Should().Be(1);
        summary.Size.Should().Be(25);
        summary.CellCount.Should().Be(625);

        _catalog.GetGeometry("composed-giant").Cells.Should().HaveCount(625);
    }

    /// <summary>
    /// And a single grid of a shape the catalogue already has is refused for being that shape,
    /// rather than for the number of grids — the structure hash is what knows, and it can say which
    /// one it already is.
    /// </summary>
    [Fact]
    public async Task TestASingleGridThatIsAlreadyABuiltInIsRefusedAsTheSameFigure()
    {
        var compose = () => _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "My nine",
            BlockSize: new PointDto(3, 3),
            Origins: [new PointDto(0, 0)]));

        await compose.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*same figure as*standard-9x9*");
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(6, 6)]
    public async Task TestABlockSideOutOfRangeIsRefused(int blockRows, int blockCols)
    {
        var compose = () => _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "Odd blocks",
            BlockSize: new PointDto(blockRows, blockCols),
            Origins: [new PointDto(0, 0), new PointDto(0, 1)]));

        await compose.Should().ThrowAsync<ArgumentException>().WithMessage("*side has to be between*");
    }

    [Fact]
    public async Task TestAShapeWithNoUsableNameIsRefused()
    {
        var blank = () => _editor.ComposeAsync(TwoBySix("   "));
        await blank.Should().ThrowAsync<ArgumentException>().WithMessage("*needs a name*");

        var punctuation = () => _editor.ComposeAsync(TwoBySix("!!!"));
        await punctuation.Should().ThrowAsync<ArgumentException>().WithMessage("*usable shape id*");
    }

    [Fact]
    public async Task TestALargeCompositionIsStillOneFigure()
    {
        // ten 9x9 grids in a chain, each sharing a corner block with the next: the upper bound
        var origins = Enumerable.Range(0, 10).Select(i => new PointDto(i * 6, i * 6)).ToList();

        var summary = await _editor.ComposeAsync(new ComposedShapeRequestDto(
            Name: "Staircase", BlockSize: new PointDto(3, 3), Origins: origins));

        summary.GridCount.Should().Be(10);
        summary.CellCount.Should().Be(10 * 81 - 9 * 9);
    }

    #endregion
    #region Abbreviations

    [Fact]
    public async Task TestAShapeKeepsTheAbbreviationItWasGiven()
    {
        var summary = await _editor.ComposeAsync(TwoBySix() with { Abbreviation = "  2x4  " });

        summary.Abbreviation.Should().Be("2x4", "the column holds what a listing shows, trimmed");

        var stored = await _context.Geometries.FirstAsync(g => g.Id == "composed-twin-four");
        stored.Abbreviation.Should().Be("2x4");
    }

    [Fact]
    public async Task TestALongAbbreviationIsCutToFive()
    {
        var summary = await _editor.ComposeAsync(TwoBySix() with { Abbreviation = "twin four" });

        summary.Abbreviation.Should().Be("twin", "cut to five and then tidied, not left with a stray space");
    }

    /// <summary>
    /// A shape always has one. A blank would be a puzzle row saying nothing about its shape, which
    /// is the thing the column exists to fix.
    /// </summary>
    [Fact]
    public async Task TestAShapeWithNoAbbreviationGetsOneFromItsShape()
    {
        var summary = await _editor.ComposeAsync(TwoBySix());

        summary.Abbreviation.Should().Be("2x4", "two grids of four symbols each");
    }

    #endregion
    #region Editing

    /// <summary>Two 4x4 grids side by side, sharing a column of blocks. A different figure.</summary>
    private static ComposedShapeRequestDto SideBySide(string name = "Twin four") => new(
        Name: name,
        BlockSize: new PointDto(2, 2),
        Origins: [new PointDto(0, 0), new PointDto(0, 2)]);

    [Fact]
    public async Task TestAShapeNothingUsesCanBeRearranged()
    {
        await _editor.ComposeAsync(TwoBySix());

        var changed = await _editor.UpdateAsync("composed-twin-four", SideBySide());

        changed.CellCount.Should().Be(24, "16 + 16 cells, of which 8 are now shared");
        changed.Extent.Should().Be(new PointDto(4, 6));

        // the row and the running catalogue have to agree, or the picker offers the old figure
        var stored = await _context.Geometries.FirstAsync(g => g.Id == "composed-twin-four");
        GeometryFactory.Origins(stored).Should().Equal([new RowCol(0, 0), new RowCol(0, 2)]);
        stored.CellCount.Should().Be(24);
        _catalog.GetGeometry("composed-twin-four").Cells.Should().HaveCount(24);
    }

    /// <summary>
    /// The id is what the catalogue, the puzzle type and any link already say, so it stays put the
    /// way a renamed collection's does.
    /// </summary>
    [Fact]
    public async Task TestRenamingAShapeKeepsItsIdAndCarriesTheNameToItsType()
    {
        await _editor.ComposeAsync(TwoBySix());

        var renamed = await _editor.UpdateAsync(
            "composed-twin-four", TwoBySix("Twin four, tidied") with { Abbreviation = "T4" });

        renamed.Id.Should().Be("composed-twin-four");
        renamed.Name.Should().Be("Twin four, tidied");
        renamed.Abbreviation.Should().Be("T4");

        // the type carries the shape's name for want of one of its own, and a puzzle points at the
        // type: leaving it behind would put the old name in every listing that reads one
        var type = await _context.PuzzleTypes.FirstAsync(t => t.GeometryId == "composed-twin-four");
        type.Name.Should().Be("Twin four, tidied");
    }

    /// <summary>
    /// A shape compared with itself is not a twin. Without that, changing only the name would be
    /// refused for being the figure it already is.
    /// </summary>
    [Fact]
    public async Task TestAnEditThatChangesOnlyTheNameIsNotItsOwnTwin()
    {
        await _editor.ComposeAsync(TwoBySix());

        var renamed = await _editor.UpdateAsync("composed-twin-four", TwoBySix("Still the same figure"));

        renamed.Name.Should().Be("Still the same figure");
    }

    [Fact]
    public async Task TestAnEditIntoAFigureAnotherShapeAlreadyIsIsRefused()
    {
        await _editor.ComposeAsync(TwoBySix());
        await _editor.ComposeAsync(SideBySide("Side by side"));

        // rearranged into the figure the first one already has
        var collide = () => _editor.UpdateAsync("composed-side-by-side", TwoBySix("Side by side"));

        await collide.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*same figure as*composed-twin-four*");
    }

    /// <summary>
    /// The rule deleting a shape follows, for the same reason: a puzzle is a value string in cell-id
    /// order, so moving a grid would re-number the cells and silently make every stored puzzle of
    /// that shape a different puzzle.
    /// </summary>
    [Fact]
    public async Task TestAShapeWithPuzzlesOnItCannotBeRearranged()
    {
        await _editor.ComposeAsync(TwoBySix());
        await SaveAPuzzleOnAsync("composed-twin-four");

        var change = () => _editor.UpdateAsync("composed-twin-four", SideBySide());

        await change.Should().ThrowAsync<InvalidOperationException>().WithMessage("*1 puzzle*");
        await change.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*name and short name can still be changed*", "the refusal says the way out");

        var stored = await _context.Geometries.FirstAsync(g => g.Id == "composed-twin-four");
        GeometryFactory.Origins(stored).Should().Equal([new RowCol(0, 0), new RowCol(2, 2)],
            "nothing was changed");
    }

    /// <summary>
    /// What puzzles fix is the figure, and only the figure. A short name is a label no puzzle reads,
    /// and a shape stuck for good with the one it was given in its first minute is the bug this
    /// pins shut.
    /// </summary>
    [Fact]
    public async Task TestAShapeWithPuzzlesOnItCanStillBeRenamed()
    {
        await _editor.ComposeAsync(TwoBySix());
        await SaveAPuzzleOnAsync("composed-twin-four");

        var renamed = await _editor.UpdateAsync(
            "composed-twin-four", TwoBySix("Twin four, tidied") with { Abbreviation = "T4" });

        renamed.Id.Should().Be("composed-twin-four");
        renamed.Name.Should().Be("Twin four, tidied");
        renamed.Abbreviation.Should().Be("T4");

        var stored = await _context.Geometries.FirstAsync(g => g.Id == "composed-twin-four");
        stored.Abbreviation.Should().Be("T4");
        _catalog.GetSummaries().Single(g => g.Id == "composed-twin-four").Abbreviation
            .Should().Be("T4", "the picker and the row have to agree");
    }

    /// <summary>
    /// The same figure dragged into place in another order is the same figure, so a rename sent
    /// alongside it is not a rearrangement. The server puts origins in reading order either way.
    /// </summary>
    [Fact]
    public async Task TestReorderingTheSameOriginsIsNotARearrangement()
    {
        await _editor.ComposeAsync(TwoBySix());
        await SaveAPuzzleOnAsync("composed-twin-four");

        var renamed = await _editor.UpdateAsync("composed-twin-four", TwoBySix("Twin four, tidied") with
        {
            Origins = [new PointDto(2, 2), new PointDto(0, 0)]
        });

        renamed.Name.Should().Be("Twin four, tidied");
    }

    [Fact]
    public async Task TestAShapeNothingIsLaidOutOnCanBeRearrangedWhateverKindItIs()
    {
        // Where a shape came from is not a reason to freeze it. `standard-9x9` is protected by the
        // puzzles written against it, and in a store with none there is nothing to protect: a
        // person who wants their catalogue to hold something else there is entitled to it.
        var changed = await _editor.UpdateAsync("standard-9x9", TwoBySix("Twin four"));

        changed.Id.Should().Be("standard-9x9", "a rearrangement never moves a shape to a new id");
        changed.CellCount.Should().Be(28, "16 + 16 cells, of which 4 are shared");
        changed.GridCount.Should().Be(2);

        // and the running catalogue draws the new figure, not the one the constructor knows
        _catalog.GetSummary("standard-9x9").CellCount.Should().Be(28);
    }

    [Fact]
    public async Task TestARearrangedBuiltInSurvivesTheNextStart()
    {
        // The same thing that used to undo a rename would undo this: the seed ran on every start
        // and wrote its own recipe back over the row.
        await _editor.UpdateAsync("standard-9x9", TwoBySix("Twin four"));

        await CatalogueSeed.ApplyAsync(_context);

        var stored = _context.Geometries.Single(g => g.Id == "standard-9x9");
        stored.CellCount.Should().Be(28);
        stored.GridCount.Should().Be(2);

        // and a catalogue built from scratch, as one is at start, takes the row over its own list
        var restarted = new GeometryCatalog();
        restarted.RegisterKnown(_context.Geometries.ToList());

        restarted.GetSummary("standard-9x9").CellCount.Should().Be(28);
    }

    [Fact]
    public async Task TestEditingAnUnknownShapeIsNotFound()
    {
        var change = () => _editor.UpdateAsync("composed-nothing", TwoBySix());

        await change.Should().ThrowAsync<KeyNotFoundException>();
    }

    /// <summary>
    /// An edited shape keeps its position in the order geometries are offered in. Remove-then-add
    /// would send it to the end of the picker, which reads as a different shape having appeared.
    /// </summary>
    [Fact]
    public async Task TestAnEditedShapeKeepsItsPlaceInThePicker()
    {
        await _editor.ComposeAsync(TwoBySix());
        await _editor.ComposeAsync(SideBySide("Side by side"));

        var before = _catalog.Ids.ToList();
        await _editor.UpdateAsync("composed-twin-four", TwoBySix("Twin four, tidied"));

        _catalog.Ids.Should().Equal(before);
    }

    #endregion
    #region Renaming

    [Fact]
    public async Task TestABuiltInShapeCanBeRenamed()
    {
        // The figure of a built-in is what the rest of the solution is tested against and lives in
        // code. What it is called does not: it is a label nothing reads back, and somebody filing
        // puzzles has as much right to name "Standard 9x9" as they do a shape they arranged.
        var renamed = await _editor.RenameAsync(
            "standard-9x9", new GeometryLabelRequestDto("Daily nine", "D9"));

        renamed.Id.Should().Be("standard-9x9", "a rename never moves a shape to a new id");
        renamed.Name.Should().Be("Daily nine");
        renamed.Abbreviation.Should().Be("D9");

        // and the running catalogue says so too, without a restart
        _catalog.GetSummary("standard-9x9").Name.Should().Be("Daily nine");
        _catalog.GetSummary("standard-9x9").Abbreviation.Should().Be("D9");
    }

    [Fact]
    public async Task TestARenamedBuiltInSurvivesTheNextStart()
    {
        // The one that matters. The seed runs on every start and used to write the description back
        // over whatever was there, so a rename looked like it had worked and was gone by morning —
        // the same "your change was undone by the next run" the rest of the store is built to avoid.
        await _editor.RenameAsync("standard-9x9", new GeometryLabelRequestDto("Daily nine", "D9"));

        await CatalogueSeed.ApplyAsync(_context);

        var stored = _context.Geometries.Single(g => g.Id == "standard-9x9");
        stored.Name.Should().Be("Daily nine");
        stored.Abbreviation.Should().Be("D9");

        // and a catalogue built from scratch, as one is at start, picks the stored labels up
        var restarted = new GeometryCatalog();
        restarted.RegisterKnown(_context.Geometries.ToList());

        restarted.GetSummary("standard-9x9").Name.Should().Be("Daily nine");
        restarted.GetSummary("standard-9x9").Abbreviation.Should().Be("D9");
    }

    [Fact]
    public async Task TestARenameLeavesTheFigureExactlyWhereItWas()
    {
        // What makes renaming safe on a shape with puzzles on it: the structure hash is what a
        // stored value string is written in terms of, and a label does not touch it.
        var before = _context.Geometries.Single(g => g.Id == "cross5-9x9");
        string hash = before.StructureHash;
        string parameters = before.Parameters;

        await _editor.RenameAsync("cross5-9x9", new GeometryLabelRequestDto("The cross"));

        var after = _context.Geometries.Single(g => g.Id == "cross5-9x9");
        after.StructureHash.Should().Be(hash);
        after.Parameters.Should().Be(parameters);
        after.Kind.Should().Be(before.Kind);
    }

    [Fact]
    public async Task TestClearingTheShortNameGoesBackToTheOneTheShapeImplies()
    {
        await _editor.RenameAsync("standard-9x9", new GeometryLabelRequestDto("Daily nine", "D9"));

        var cleared = await _editor.RenameAsync("standard-9x9", new GeometryLabelRequestDto("Daily nine"));

        cleared.Abbreviation.Should().Be("9x9");
    }

    [Fact]
    public async Task TestARenameCarriesToThePuzzleTypesThatBorrowTheName()
    {
        // A type has no name of its own and shows the shape's, so leaving it behind would put the
        // old name in every listing that reads a type rather than a geometry.
        await _editor.RenameAsync("standard-4x4", new GeometryLabelRequestDto("Tiny"));

        _context.PuzzleTypes.Where(t => t.GeometryId == "standard-4x4")
            .Select(t => t.Name).Should().AllBe("Tiny");
    }

    [Fact]
    public async Task TestAShapeWithNoNameIsRefused()
    {
        var rename = () => _editor.RenameAsync("standard-9x9", new GeometryLabelRequestDto("  "));

        await rename.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task TestRenamingAShapeThatIsNotThereIsSaidToBeMissing()
    {
        var rename = () => _editor.RenameAsync("no-such-shape", new GeometryLabelRequestDto("Anything"));

        await rename.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestABuiltInWithPuzzlesOnItIsFrozenLikeAnyOtherShape()
    {
        // The rule that replaced the built-in exemption, and the one that was always doing the real
        // work: a figure is fixed by what is written against it.
        await SaveAPuzzleOnAsync("standard-9x9");

        var rearrange = () => _editor.UpdateAsync("standard-9x9", TwoBySix("Not any more"));

        (await rearrange.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*puzzle*");

        // and renaming it is still fine, which is the whole point of the two being separate
        var renamed = await _editor.RenameAsync("standard-9x9", new GeometryLabelRequestDto("Daily nine"));
        renamed.Name.Should().Be("Daily nine");
    }

    #endregion
    #region Usage

    /// <summary>
    /// What a client needs before offering to change or delete a shape. Asked of the store, because
    /// the catalogue that lists the shapes has never seen a puzzle.
    /// </summary>
    [Fact]
    public async Task TestUsageCountsThePuzzlesOnEveryShape()
    {
        await _editor.ComposeAsync(TwoBySix());
        await _editor.ComposeAsync(SideBySide("Side by side"));
        await SaveAPuzzleOnAsync("composed-twin-four");
        await SaveAPuzzleOnAsync("standard-9x9");

        var usage = await _editor.GetUsageAsync();

        // Every shape, the built-ins included: what may be done to one turns on its puzzle count
        // now, so a shape left out of this is a shape the editor would offer to rearrange.
        usage.Select(u => u.Id).Should().Contain(CatalogueSeed.GeometryIds);
        usage.Single(u => u.Id == "composed-twin-four").PuzzleCount.Should().Be(1);
        usage.Single(u => u.Id == "composed-side-by-side").PuzzleCount.Should().Be(0);
        usage.Single(u => u.Id == "standard-9x9").PuzzleCount.Should().Be(1);
        usage.Single(u => u.Id == "standard-4x4").PuzzleCount.Should().Be(0);
    }

    #endregion
    #region Deleting

    [Fact]
    public async Task TestDeletingAShapeTakesItOutOfTheStoreAndThePicker()
    {
        await _editor.ComposeAsync(TwoBySix());

        await _editor.DeleteAsync("composed-twin-four");

        _catalog.Contains("composed-twin-four").Should().BeFalse();
        _catalog.Ids.Should().NotContain("composed-twin-four");
        (await _context.Geometries.AnyAsync(g => g.Id == "composed-twin-four")).Should().BeFalse();
        (await _context.PuzzleTypes.AnyAsync(t => t.GeometryId == "composed-twin-four")).Should().BeFalse();
    }

    [Fact]
    public async Task TestAShapeNothingIsLaidOutOnCanBeDeletedWhateverKindItIs()
    {
        await _editor.DeleteAsync("cross5-9x9");

        _catalog.Contains("cross5-9x9").Should().BeFalse();
        _context.Geometries.Any(g => g.Id == "cross5-9x9").Should().BeFalse();
    }

    [Fact]
    public async Task TestABuiltInWithPuzzlesOnItCannotBeDeleted()
    {
        await SaveAPuzzleOnAsync("cross5-9x9");

        var delete = () => _editor.DeleteAsync("cross5-9x9");

        (await delete.Should().ThrowAsync<InvalidOperationException>()).WithMessage("*puzzle*");
    }

    [Fact]
    public async Task TestAnUnknownShapeIsNotFound()
    {
        var delete = () => _editor.DeleteAsync("composed-nothing");

        await delete.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TestAShapeWithPuzzlesOnItCannotBeDeleted()
    {
        await _editor.ComposeAsync(TwoBySix());
        await SaveAPuzzleOnAsync("composed-twin-four");

        var delete = () => _editor.DeleteAsync("composed-twin-four");

        await delete.Should().ThrowAsync<InvalidOperationException>().WithMessage("*1 puzzle stored*");
        _catalog.Contains("composed-twin-four").Should().BeTrue("nothing was deleted");
    }

    [Fact]
    public async Task TestAShapeCanBeDeletedOnceItsPuzzlesAre()
    {
        // The way out of the refusal above, and the reason a puzzle can be deleted at all: a shape
        // somebody tried out is only removable after the puzzles they laid out on it are.
        await _editor.ComposeAsync(TwoBySix());
        var saved = await SaveAPuzzleOnAsync("composed-twin-four");

        await new LibraryEditor(_context, new PuzzleService(_catalog, new SolverPool(_catalog)))
            .DeletePuzzleAsync(saved.Id);
        await _editor.DeleteAsync("composed-twin-four");

        _catalog.Contains("composed-twin-four").Should().BeFalse();
    }

    #endregion
    #region Private and protected members

    /// <summary>
    /// Stores one puzzle on a shape, whatever size it is. One clue in the first cell is enough to be
    /// a stored puzzle, and what these tests want is a shape something depends on.
    /// </summary>
    private Task<PuzzleSummaryDto> SaveAPuzzleOnAsync(string geometryId)
    {
        int cells = _catalog.GetSummary(geometryId).CellCount;

        return new LibraryEditor(_context, new PuzzleService(_catalog, new SolverPool(_catalog)))
            .SavePuzzleAsync(
                LibraryEditor.DefaultUserCollectionId,
                new SavePuzzleRequestDto(geometryId, "1" + new string('0', cells - 1)));
    }

    #endregion
}
