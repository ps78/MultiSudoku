namespace SudokuLib.Tests;

/// <summary>
/// Tests for the pieces the strategies are built on: cell visibility, the almost locked set
/// finder and the deadly pattern frame finder.
/// </summary>
public class TestStrategyHelpers
{
    #region Shared

    /// <summary>
    /// A partly solved 9x9 with plenty of bi-value cells
    /// </summary>
    private const string Position =
        "000000230603008500900030180000467953536129800497385612351976428789000360264803790";

    private static Sudoku Standard() => new((3, 3), Position);

    #endregion
    #region Cell.Sees

    [Fact]
    public void TestCellSeesPeersInEveryPartition()
    {
        var s = new Sudoku((3, 3));

        s.Cell(0, 0).Sees(s.Cell(0, 5)).Should().BeTrue("same row");
        s.Cell(0, 0).Sees(s.Cell(5, 0)).Should().BeTrue("same column");
        s.Cell(0, 0).Sees(s.Cell(1, 1)).Should().BeTrue("same block");
        s.Cell(0, 0).Sees(s.Cell(4, 5)).Should().BeFalse("no shared partition");
        s.Cell(0, 0).Sees(s.Cell(0, 0)).Should().BeFalse("a cell does not see itself");
    }

    [Fact]
    public void TestCellSeesAcrossTheGridsOfAMultiSudoku()
    {
        var multi = new MultiSudoku(ProxyBuilder.Build5CrossMultiSudoku((3, 3)),
                                    new SymbolSet(9), "cross");

        // a cell of the block shared by the centre and one corner grid belongs to partitions
        // of both, so it sees cells that are in neither grid together
        var shared = multi.Cells.First(c => c.Sudokus.Count == 2);
        var partners = shared.Partitions.SelectMany(p => p).Distinct().Where(shared.Sees).ToArray();

        shared.Sudokus.Should().HaveCount(2);
        partners.Should().Contain(c => c.Sudokus.Count == 1 && c.Sudokus[0] == shared.Sudokus[0]);
        partners.Should().Contain(c => c.Sudokus.Count == 1 && c.Sudokus[0] == shared.Sudokus[1]);
    }

    #endregion
    #region CommonPeers

    [Fact]
    public void TestCommonPeersOfTwoCellsInARow()
    {
        var s = new Sudoku((3, 3));

        var peers = new[] { s.Cell(0, 0), s.Cell(0, 8) }.CommonPeers().ToArray();

        // only the rest of the row sees both corners
        peers.Should().HaveCount(7);
        peers.Should().OnlyContain(c => s.Rows[0].Contains(c));
    }

    [Fact]
    public void TestCommonPeersExcludesTheCellsThemselves()
    {
        var s = new Sudoku((3, 3));
        var group = new[] { s.Cell(4, 4), s.Cell(4, 5) };

        group.CommonPeers().Should().NotContain(group);
        group.CommonPeers().Should().OnlyContain(c => group.All(g => g.Sees(c)));
    }

    [Fact]
    public void TestCommonPeersSkipsSolvedCells()
    {
        var s = Standard();

        new[] { s.Cell(0, 0), s.Cell(0, 1) }.CommonPeers()
            .Should().OnlyContain(c => c.Empty);
    }

    [Fact]
    public void TestCommonPeersOfAnEmptyGroupIsEmpty()
        => Array.Empty<Cell>().CommonPeers().Should().BeEmpty();

    #endregion
    #region AlmostLockedSet

    [Fact]
    public void TestAlmostLockedSetsHaveOneCandidateMoreThanCells()
    {
        var multi = Standard().AsMultiSudoku();

        var sets = AlmostLockedSet.Find(multi.Partitions, maxSize: 4).ToArray();

        sets.Should().NotBeEmpty();
        sets.Should().OnlyContain(a => a.Symbols.Count == a.Count + 1);
        sets.Should().OnlyContain(a => a.Count >= 1 && a.Count <= 4);
        sets.Should().OnlyContain(a => a.Cells.All(c => a.Partition.Contains(c) && c.Empty));
    }

    [Fact]
    public void TestEveryBiValueCellIsAnAlmostLockedSet()
    {
        var multi = Standard().AsMultiSudoku();
        var sets = AlmostLockedSet.Find(multi.Partitions, maxSize: 1).ToArray();

        var biValue = multi.Cells.Where(c => c.PencilMarks.CountSet == 2).ToArray();

        biValue.Should().NotBeEmpty();
        foreach (var cell in biValue)
            sets.Where(a => a.Cells[0] == cell)
                .Should().HaveCount(cell.Partitions.Count, "one set per partition of the cell");

        // and nothing else is, a single cell needs exactly two candidates
        sets.Should().OnlyContain(a => a.Cells[0].PencilMarks.CountSet == 2);
    }

    [Fact]
    public void TestMaxSizeIsHonoured()
    {
        var multi = Standard().AsMultiSudoku();

        AlmostLockedSet.Find(multi.Partitions, maxSize: 2)
            .Should().OnlyContain(a => a.Count <= 2);
    }

    [Fact]
    public void TestRestrictedCommonCandidate()
    {
        var multi = Standard().AsMultiSudoku();
        var sets = AlmostLockedSet.Find(multi.Partitions, maxSize: 2).ToArray();

        foreach (var pair in sets.Where(a => a.Count == 1).Take(200).Combinations(2).Take(2000))
        {
            var (first, second) = (pair[0], pair[1]);
            foreach (var symbol in first.Symbols.Intersect(second.Symbols))
                first.IsRestrictedCommon(second, symbol)
                    .Should().Be(first.Cells[0].Sees(second.Cells[0]),
                                 "for single cells the restriction is just visibility");
        }
    }

    [Fact]
    public void TestOverlapDetection()
    {
        var multi = Standard().AsMultiSudoku();
        var sets = AlmostLockedSet.Find(multi.Partitions, maxSize: 2).ToArray();
        var single = sets.First(a => a.Count == 1);

        single.Overlaps(single).Should().BeTrue();
        sets.Where(a => a.Cells.Contains(single.Cells[0]))
            .Should().OnlyContain(a => a.Overlaps(single));
    }

    #endregion
    #region DeadlyPattern

    [Fact]
    public void TestRectanglesSpanTwoRowsTwoColumnsAndTwoBlocks()
    {
        var s = Standard();

        var rectangles = DeadlyPattern.Rectangles(s).ToArray();

        rectangles.Should().NotBeEmpty();
        foreach (var rect in rectangles)
        {
            rect.Corners.Should().HaveCount(4).And.OnlyHaveUniqueItems();
            rect.Corners.Should().OnlyContain(c => c.Empty);
            rect.Corners.Select(c => c.Row(s)).Distinct().Should().HaveCount(2);
            rect.Corners.Select(c => c.Col(s)).Distinct().Should().HaveCount(2);
            rect.Corners.Select(c => c.Block(s)).Distinct().Should().HaveCount(2);

            // the pattern is only deadly if every corner can still take either symbol
            rect.Corners.Should().OnlyContain(c => c[rect.Symbols.Symbol1] && c[rect.Symbols.Symbol2]);
        }
    }

    [Fact]
    public void TestRectangleIsDeadlyOnAStandardGrid()
    {
        var s = new Sudoku((3, 3));

        // two rows and two columns meeting two blocks: swapping the diagonals is invisible
        DeadlyPattern.IsDeadly(s.Cell(0, 0), s.Cell(1, 1), s.Cell(0, 1), s.Cell(1, 0))
            .Should().BeTrue();
        DeadlyPattern.IsDeadly(s.Cell(0, 0), s.Cell(4, 1), s.Cell(0, 1), s.Cell(4, 0))
            .Should().BeTrue();

        // four blocks: the swap would change what each of them holds
        DeadlyPattern.IsDeadly(s.Cell(0, 0), s.Cell(4, 4), s.Cell(0, 4), s.Cell(4, 0))
            .Should().BeFalse();
    }

    [Fact]
    public void TestRectangleIsNotDeadlyWhenItBreaksTheOtherGrid()
    {
        var multi = new MultiSudoku(ProxyBuilder.Build5CrossMultiSudoku((3, 3)),
                                    new SymbolSet(9), "cross");
        var grid = multi["BottomLeft"];

        Cell[] corners = [grid.Cell(0, 0), grid.Cell(0, 6), grid.Cell(1, 0), grid.Cell(1, 6)];

        // this rectangle covers two blocks of its own grid, so the plain block count accepts
        // it, but its right hand corners sit in the block shared with the centre grid and land
        // in different rows there - swapping them would break that grid
        corners.Select(c => c.Block(grid)).Distinct().Should().HaveCount(2);
        corners.Count(c => c.Sudokus.Count == 2).Should().Be(2);

        DeadlyPattern.IsDeadly(corners[0], corners[3], corners[1], corners[2])
            .Should().BeFalse("the swap has to balance in the shared grid too");
    }

    [Fact]
    public void TestRectangleCornerNavigation()
    {
        var s = Standard();
        var rect = DeadlyPattern.Rectangles(s).First();

        // Cell and Partition are enumerable, so compare them with the identity assertions
        // rather than with FluentAssertions, which would treat them as collections
        foreach (var corner in rect.Corners)
        {
            Assert.NotSame(corner, rect.Opposite(corner));
            Assert.Same(corner, rect.Opposite(rect.Opposite(corner)));
            Assert.Same(corner.Row(s), rect.InSameRow(corner).Row(s));
            Assert.Same(corner.Col(s), rect.InSameCol(corner).Col(s));
            Assert.NotSame(rect.InSameRow(corner), rect.Opposite(corner));
            Assert.NotSame(rect.InSameCol(corner), rect.Opposite(corner));
        }
    }

    [Fact]
    public void TestExtraSymbolsExcludesThePair()
    {
        var s = Standard();

        foreach (var rect in DeadlyPattern.Rectangles(s))
            foreach (var corner in rect.Corners)
                rect.ExtraSymbols(corner).Should()
                    .BeEquivalentTo(corner.PencilMarks.GetMarksSet()
                                          .Where(x => !rect.Symbols.Contains(x)));
    }

    #endregion
}
