namespace SudokuLib.Tests;

public class TestBuild
{
    [Fact]
    public void TestBuildStandardSudoku()
    {
        var sudoku = ProxyBuilder.BuildStandardSudoku(new RowCol(4, 3), name: "sudoku1", namePrefix: "s1_");

        sudoku.Name.Should().Be("sudoku1");
        sudoku.BlockSize.Should().Be((RowCol)(4, 3));
        sudoku.Partitions.Should().HaveCount(36);
        sudoku.Partitions.Count(p => p.Type == PartitionType.Row).Should().Be(12);
        sudoku.Partitions.Count(p => p.Type == PartitionType.Column).Should().Be(12);
        sudoku.Partitions.Count(p => p.Type == PartitionType.Block).Should().Be(12);
        sudoku.Partitions.SelectMany(p => p.Cells).Distinct().Should().HaveCount(144);

        foreach (var partition in sudoku.Partitions)
            partition.Name.Should().StartWith("s1_");

        foreach (var cell in sudoku.Partitions.Where(p => p.Type== PartitionType.Row).SelectMany(p => p.Cells))
            cell.Name.Should().StartWith("s1_");
    }

    [Fact]
    public void TestBuild5CrossMultiSudoku()
    {
        // create a cross multi sudoku consisting of 5 sudokus with block size 3x2
        var multiSudoku = ProxyBuilder.Build5CrossMultiSudoku(new RowCol(3, 2), "xy_");

        multiSudoku.Sudokus.Should().HaveCount(5);
        foreach (var sudoku in multiSudoku.Sudokus)
        {
            // test properties of each sudoku
            sudoku.BlockSize.Should().Be((RowCol)(3, 2));
            sudoku.Partitions.Should().HaveCount(18);
            sudoku.Partitions.Count(p => p.Type == PartitionType.Row).Should().Be(6);
            sudoku.Partitions.Count(p => p.Type == PartitionType.Column).Should().Be(6);
            sudoku.Partitions.Count(p => p.Type == PartitionType.Block).Should().Be(6);
            sudoku.Partitions.SelectMany(p => p.Cells).Distinct().Should().HaveCount(36);

            // all partition names must have the given prefix
            foreach (var part in sudoku.Partitions)
            {
                part.Name.Should().StartWith("xy_");
                part.Cells.Should().HaveCount(6);
            }

            // all cell names must have the given prefix
            foreach (var cell in sudoku.Partitions.Where(p => p.Type == PartitionType.Row)
                                                         .SelectMany(p => p.Cells))
                cell.Name.Should().StartWith("xy_");
        }

        // check total number of unique cells
        multiSudoku.Sudokus
            .SelectMany(s => s.Partitions)
            .SelectMany(p => p.Cells)
            .Distinct()
            .Should().HaveCount(156);

        // check total number of unique partitions
        multiSudoku.Sudokus
            .SelectMany(s => s.Partitions)
            .Distinct()
            .Should().HaveCount(86);
    }

    [Fact]
    public void TestSudokuProxyEquals()
    {
        var sudoku = ProxyBuilder.BuildStandardSudoku((3, 3), "a");
        SudokuProxy? nullProxy = null;

        sudoku.Equals(sudoku).Should().BeTrue();
        sudoku.Equals(ProxyBuilder.BuildStandardSudoku((3, 3), "a")).Should().BeTrue();

        sudoku.Equals(nullProxy).Should().BeFalse();
        sudoku.Equals(ProxyBuilder.BuildStandardSudoku((3, 3), "b")).Should().BeFalse();
        sudoku.Equals(ProxyBuilder.BuildStandardSudoku((2, 3), "a")).Should().BeFalse();
    }

    [Fact]
    public void TestPartitionProxyEquals()
    {
        var cells = Enumerable.Range(1, 3).Select(i => new CellProxy($"c{i}")).ToArray();
        var part = new PartitionProxy("Row 1", PartitionType.Row, cells);
        PartitionProxy? nullPart = null;

        // the cells of a partition form a set, their order carries no meaning
        part.Equals(new PartitionProxy("Row 1", PartitionType.Row, cells.Reverse()))
            .Should().BeTrue();

        part.Equals(nullPart).Should().BeFalse();
        part.Equals(new PartitionProxy("Row 2", PartitionType.Row, cells)).Should().BeFalse();
        part.Equals(new PartitionProxy("Row 1", PartitionType.Column, cells)).Should().BeFalse();
        part.Equals(new PartitionProxy("Row 1", PartitionType.Row, cells.Take(2))).Should().BeFalse();
        part.Equals(new PartitionProxy("Row 1", PartitionType.Row,
                        [cells[0], cells[1], new CellProxy("other")])).Should().BeFalse();
    }

    [Fact]
    public void TestMultiSudokuProxyEquals()
    {
        var standard = ProxyBuilder.BuildStandardMultiSudoku((3, 3));
        MultiSudokuProxy? nullProxy = null;

        standard.Equals(standard).Should().BeTrue();
        standard.Equals(ProxyBuilder.BuildStandardMultiSudoku((3, 3))).Should().BeTrue();

        standard.Equals(nullProxy).Should().BeFalse();
        standard.Equals(ProxyBuilder.Build5CrossMultiSudoku((3, 3))).Should().BeFalse();
        standard.Equals(ProxyBuilder.BuildStandardMultiSudoku((2, 3))).Should().BeFalse();

        // 6x6 with 2x3 blocks is a different structure than 6x6 with 3x2 blocks
        ProxyBuilder.BuildStandardMultiSudoku((2, 3))
            .Equals(ProxyBuilder.BuildStandardMultiSudoku((3, 2)))
            .Should().BeFalse();
    }

    [Fact]
    public void TestProxyEqualsRegeneratedProxy()
    {
        // a proxy regenerated from a live MultiSudoku must equal the proxy that describes
        // the same structure, otherwise SimpleMultiSolver rejects puzzles it can solve
        var built = ProxyBuilder.BuildStandardMultiSudoku((3, 3));
        var regenerated = new Sudoku((3, 3)).AsMultiSudoku().Proxy;

        built.Equals(regenerated).Should().BeTrue();
        regenerated.Equals(built).Should().BeTrue();

        var cross = ProxyBuilder.Build5CrossMultiSudoku((3, 2));
        var regeneratedCross = new MultiSudoku(cross, new SymbolSet(6), "").Proxy;

        cross.Equals(regeneratedCross).Should().BeTrue();
    }

    [Fact]
    public void TestStandardSudokuTopology()
    {
        var proxy = ProxyBuilder.BuildStandardMultiSudoku((3, 3));

        proxy.HasTopology.Should().BeTrue();
        proxy.Extent.Should().Be((RowCol)(9, 9));
        proxy.Topology.Should().HaveCount(81);

        // a single grid maps straight onto the coordinate space, 0-based
        proxy.Topology["1-1"].Should().Be((RowCol)(0, 0));
        proxy.Topology["1-9"].Should().Be((RowCol)(0, 8));
        proxy.Topology["9-1"].Should().Be((RowCol)(8, 0));
        proxy.Topology["9-9"].Should().Be((RowCol)(8, 8));

        // every cell has its own place
        proxy.Topology.Values.Distinct().Should().HaveCount(81);
    }

    [Fact]
    public void TestNonSquareBlockTopology()
    {
        // 6x6 grid made of 3x2 blocks
        var proxy = ProxyBuilder.BuildStandardMultiSudoku((3, 2));

        proxy.Extent.Should().Be((RowCol)(6, 6));
        proxy.Topology.Should().HaveCount(36);
        proxy.Topology["6-6"].Should().Be((RowCol)(5, 5));
    }

    [Fact]
    public void TestCrossTopology()
    {
        var proxy = ProxyBuilder.Build5CrossMultiSudoku((3, 3));

        proxy.HasTopology.Should().BeTrue();

        // 5 grids of 81 cells sharing 4 blocks of 9 cells
        proxy.Topology.Should().HaveCount(5 * 81 - 4 * 9);
        proxy.Extent.Should().Be((RowCol)(21, 21));

        // the outer grids sit at the corners
        proxy.Topology["TL 1-1"].Should().Be((RowCol)(0, 0));
        proxy.Topology["TR 1-9"].Should().Be((RowCol)(0, 20));
        proxy.Topology["BL 9-1"].Should().Be((RowCol)(20, 0));
        proxy.Topology["BR 9-9"].Should().Be((RowCol)(20, 20));

        // the centre grid overlaps each of them by one block. The shared cells keep the name of
        // the outer grid, and the centre grid places them at the very same coordinates - which is
        // what BuildTopology verifies rather than assumes
        proxy.Topology["TL 7-7"].Should().Be((RowCol)(6, 6));
        proxy.Topology["TL 9-9"].Should().Be((RowCol)(8, 8));
        proxy.Topology["C 4-4"].Should().Be((RowCol)(9, 9));
        proxy.Topology["BR 1-1"].Should().Be((RowCol)(12, 12));

        // no two cells share a position
        proxy.Topology.Values.Distinct().Should().HaveCount(proxy.Topology.Count);
    }

    [Fact]
    public void TestTopologyByIdMatchesCellIds()
    {
        var proxy = ProxyBuilder.Build5CrossMultiSudoku((3, 3));
        var sudoku = new MultiSudoku(proxy, new SymbolSet(9), "cross");

        var byId = proxy.TopologyById();

        byId.Should().HaveCount(sudoku.Cells.Count);
        foreach (var cell in sudoku.Cells)
            byId[cell.Id].Should().Be(proxy.Topology[cell.Name]);
    }

    [Fact]
    public void TestRegeneratedProxyKeepsTopologyForASingleGrid()
    {
        // AsMultiSudoku() regenerates the proxy; a single grid has only one possible layout,
        // so the regenerated proxy must still be drawable
        var regenerated = new Sudoku((3, 3)).AsMultiSudoku().Proxy;

        regenerated.HasTopology.Should().BeTrue();
        regenerated.Extent.Should().Be((RowCol)(9, 9));
        regenerated.Topology["5-3"].Should().Be((RowCol)(4, 2));
    }

    [Fact]
    public void TestHandBuiltProxyHasNoTopology()
    {
        // a proxy assembled without the builder knows no geometry and must say so rather than
        // invent coordinates
        var cells = Enumerable.Range(1, 4).Select(i => new CellProxy($"c{i}")).ToArray();
        var partitions = new[]
        {
            new PartitionProxy("Row 1", PartitionType.Row, cells[..2]),
            new PartitionProxy("Row 2", PartitionType.Row, cells[2..]),
            new PartitionProxy("Column 1", PartitionType.Column, [cells[0], cells[2]]),
            new PartitionProxy("Column 2", PartitionType.Column, [cells[1], cells[3]]),
        };
        var proxy = new MultiSudokuProxy([new SudokuProxy("s", (2, 1), partitions)]);

        proxy.HasTopology.Should().BeFalse();
        var act = () => proxy.Topology;
        act.Should().Throw<InvalidOperationException>();
    }
}
