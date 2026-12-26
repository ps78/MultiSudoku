namespace SudokuLib.Tests;

/// <summary>
/// <c>ProxyBuilder.BuildComposedMultiSudoku</c>: several grids of one shape at given origins,
/// sharing the blocks they overlap in.
/// <para>
/// The cross is the reference case throughout. It was built by hand, block by named block, and it
/// is the geometry every stored cross puzzle is written against — so the general builder placing
/// five grids at the cross's origins and arriving at the same figure is the strongest evidence
/// there is that the general path is the same path.
/// </para>
/// </summary>
public class TestComposedBuild
{
    /// <summary>
    /// The origins the 5-cross puts its grids at, for a given block shape. Read off
    /// <c>Build5CrossMultiSudoku</c> rather than derived again, so the two cannot drift.
    /// </summary>
    private static IReadOnlyList<RowCol> CrossOrigins(RowCol blockSize)
    {
        var cross = ProxyBuilder.Build5CrossMultiSudoku(blockSize);

        return [.. cross.Sudokus.Select(s => cross.TryGetOrigin(s, out var origin) ? origin : default)];
    }

    /// <summary>Every cell's place in the shared space, sorted, so two figures can be compared.</summary>
    private static IReadOnlyList<RowCol> Places(MultiSudokuProxy proxy) =>
        [.. proxy.Topology.Values.OrderBy(rc => rc.Row).ThenBy(rc => rc.Col)];

    [Theory]
    [InlineData(3, 3)]
    [InlineData(3, 2)]
    public void TestComposingAtTheCrossOriginsRebuildsTheCross(int blockRows, int blockCols)
    {
        var blockSize = new RowCol(blockRows, blockCols);
        var cross = ProxyBuilder.Build5CrossMultiSudoku(blockSize);
        var composed = ProxyBuilder.BuildComposedMultiSudoku(blockSize, CrossOrigins(blockSize));

        composed.Sudokus.Should().HaveCount(cross.Sudokus.Count);
        composed.Size.Should().Be(cross.Size);
        composed.AllCells.Should().HaveCount(cross.AllCells.Count());
        composed.AllPartitions.Should().HaveCount(cross.AllPartitions.Count());
        composed.Extent.Should().Be(cross.Extent);

        // The names differ — the cross calls its grids Center and TopLeft, a composition calls them
        // Grid 1..5 — so what is compared is the figure: one cell per place, in the same places.
        Places(composed).Should().Equal(Places(cross));
    }

    [Fact]
    public void TestASharedBlockIsOnePartitionBelongingToBothGrids()
    {
        // two 4x4 grids meeting corner to corner, overlapping in one 2x2 block
        var composed = ProxyBuilder.BuildComposedMultiSudoku(
            new RowCol(2, 2), [new RowCol(0, 0), new RowCol(2, 2)]);

        composed.AllCells.Should().HaveCount(28, "16 + 16 cells, of which 4 are shared");

        // 12 partitions each, and the shared block is one of them rather than one each
        composed.AllPartitions.Should().HaveCount(23);

        var shared = composed.AllPartitions
            .Where(p => composed.Sudokus.Count(s => s.Partitions.Contains(p)) > 1)
            .ToList();

        shared.Should().HaveCount(1);
        shared[0].Type.Should().Be(PartitionType.Block);
        shared[0].Cells.Should().HaveCount(4);
    }

    [Fact]
    public void TestASharedCellReportsEveryGridItBelongsTo()
    {
        var composed = ProxyBuilder.BuildComposedMultiSudoku(
            new RowCol(2, 2), [new RowCol(0, 0), new RowCol(2, 2)]);

        var shared = composed.AllCells
            .Where(c => composed.Sudokus.Count(s => s.AllCells.Contains(c)) > 1)
            .ToList();

        shared.Should().HaveCount(4, "the overlap is one 2x2 block");

        // and both grids place them where the overlap is: rows 2-3, columns 2-3
        foreach (var cell in shared)
        {
            composed.Topology[cell.Name].Row.Should().BeInRange(2, 3);
            composed.Topology[cell.Name].Col.Should().BeInRange(2, 3);
        }
    }

    [Fact]
    public void TestEveryPartitionStillHoldsExactlySizeCells()
    {
        // three 9x9 grids in a diagonal chain, each sharing a corner block with the next
        var composed = ProxyBuilder.BuildComposedMultiSudoku(
            new RowCol(3, 3), [new RowCol(0, 0), new RowCol(6, 6), new RowCol(12, 12)]);

        composed.AllPartitions.Should().OnlyContain(p => p.Cells.Count == 9);
        composed.AllCells.Should().HaveCount(3 * 81 - 2 * 9);
    }

    [Fact]
    public void TestAComposedProxyBecomesAMultiSudoku()
    {
        // The MultiSudoku constructor runs the structural checks: every partition the size of the
        // symbol set, and no two partitions or cells sharing a name. Non-square blocks and a wide
        // overlap on purpose — the middle grid shares three whole columns with the left one, so
        // three column partitions coincide as well as three blocks.
        var composed = ProxyBuilder.BuildComposedMultiSudoku(
            new RowCol(2, 3), [new RowCol(0, 0), new RowCol(0, 3), new RowCol(2, 6)]);

        var sudoku = new MultiSudoku(composed, new SymbolSet(6), "composed");

        sudoku.Cells.Should().HaveCount(composed.AllCells.Count());
        sudoku.Count.Should().Be(3);
        sudoku.Partitions.Should().HaveCount(composed.AllPartitions.Count());
    }

    [Fact]
    public void TestOneGridIsJustAStandardGrid()
    {
        var composed = ProxyBuilder.BuildComposedMultiSudoku(new RowCol(3, 3), [new RowCol(0, 0)]);

        composed.Sudokus.Should().HaveCount(1);
        composed.AllCells.Should().HaveCount(81);
        composed.Extent.Should().Be(new RowCol(9, 9));
    }

    [Fact]
    public void TestTheFigureIsDrawableAndNoTwoCellsClaimOnePlace()
    {
        var composed = ProxyBuilder.BuildComposedMultiSudoku(
            new RowCol(3, 3), [new RowCol(0, 0), new RowCol(0, 6), new RowCol(6, 3)]);

        composed.HasTopology.Should().BeTrue();
        composed.Topology.Should().HaveCount(composed.AllCells.Count());
        composed.Topology.Values.Distinct().Should().HaveCount(composed.AllCells.Count());

        // three 9x9 grids: the top two overlapping in three blocks, the third under both
        composed.Extent.Should().Be(new RowCol(15, 15));
    }

    [Fact]
    public void TestAGridOffTheBlockLatticeIsRefused()
    {
        // one cell down from a block boundary, which would put a shared cell in two blocks at once
        var build = () => ProxyBuilder.BuildComposedMultiSudoku(
            new RowCol(3, 3), [new RowCol(0, 0), new RowCol(7, 6)]);

        build.Should().Throw<ArgumentException>().WithMessage("*whole number of 3x3 blocks*");
    }

    [Fact]
    public void TestTwoGridsInTheSamePlaceAreRefused()
    {
        var build = () => ProxyBuilder.BuildComposedMultiSudoku(
            new RowCol(3, 3), [new RowCol(0, 0), new RowCol(0, 0)]);

        build.Should().Throw<ArgumentException>().WithMessage("*both at (0,0)*");
    }

    [Fact]
    public void TestNoGridsAtAllIsRefused()
    {
        var build = () => ProxyBuilder.BuildComposedMultiSudoku(new RowCol(3, 3), []);

        build.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TestWhetherTwoGridsOverlap()
    {
        var blockSize = new RowCol(3, 3);

        // sharing one corner block
        ProxyBuilder.GridsOverlap(blockSize, new RowCol(0, 0), new RowCol(6, 6)).Should().BeTrue();

        // touching along an edge, sharing nothing
        ProxyBuilder.GridsOverlap(blockSize, new RowCol(0, 0), new RowCol(0, 9)).Should().BeFalse();

        // corner to corner with a whole grid's worth of gap
        ProxyBuilder.GridsOverlap(blockSize, new RowCol(0, 0), new RowCol(9, 9)).Should().BeFalse();

        // side by side in one direction is not enough: an overlap needs both
        ProxyBuilder.GridsOverlap(blockSize, new RowCol(0, 0), new RowCol(3, 9)).Should().BeFalse();
    }

    [Fact]
    public void TestWhetherTheGridsFormOneFigure()
    {
        var blockSize = new RowCol(3, 3);

        ProxyBuilder.IsConnected(blockSize, [new RowCol(0, 0)]).Should().BeTrue();

        // a chain: the ends do not touch each other, but both touch the middle
        ProxyBuilder.IsConnected(blockSize,
            [new RowCol(0, 0), new RowCol(6, 6), new RowCol(12, 12)]).Should().BeTrue();

        // two grids side by side with nothing shared are two puzzles on one sheet
        ProxyBuilder.IsConnected(blockSize, [new RowCol(0, 0), new RowCol(0, 9)]).Should().BeFalse();

        ProxyBuilder.IsConnected(blockSize, []).Should().BeFalse();
    }
}
