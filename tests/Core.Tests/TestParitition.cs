namespace SudokuLib.Tests;

public class TestPartition
{
    private readonly SymbolSet _symbols = new ("123");
    private readonly Cell[] _cell;

    public TestPartition()
    {
        _cell = new Cell[6];
        _cell[0] = new Cell(0, _symbols);
        _cell[1] = new Cell(1, _symbols);
        _cell[2] = new Cell(2, _symbols);
        _cell[3] = new Cell(3, _symbols);
        _cell[4] = new Cell(4, _symbols);
        _cell[5] = new Cell(5, _symbols);
    }

    [Fact]
    public void Partition_ShouldContainAllCells_AFterConstruction()
    {
        var p = new Partition(0, PartitionType.Row, _cell[0..3], _symbols);

        p.Count.Should().Be(3);

        // there must be as many cells as there are symbols in the symbolset:
        new Action(() => new Partition(0, PartitionType.Row, [_cell[0]], _symbols)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Partition_ShouldThrowExceptionIfSymbolsetIncosistentWithCells()
    {
        new Action(() => new Partition(0, PartitionType.Row, [_cell[0]], _symbols))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Partition_ShouldUpdateSolutionStateWhenCellValuesChange()
    {
        // setup cross with 5 cells:
        //        c0
        //     c3 c1 c4
        //        c2
        var pc = new Partition(0, PartitionType.Column, [_cell[0], _cell[1], _cell[2]], _symbols);
        var pr = new Partition(1, PartitionType.Row, [_cell[3], _cell[1], _cell[4]], _symbols);

        // initial state must be Open
        pc.SolutionState.Should().Be(SolutionState.Open);
        pr.SolutionState.Should().Be(SolutionState.Open);

        // setting cจ and c2 to the same value => partition must be invalid
        _cell[0].Value = _symbols[1];
        _cell[2].Value = _symbols[1];
        pc.SolutionState.Should().Be(SolutionState.Invalid);
        pr.SolutionState.Should().Be(SolutionState.Open);

        // setting c3, c1, c4 to valid values
        _cell[3].Value = _symbols[1];
        _cell[1].Value = _symbols[2];
        _cell[4].Value = _symbols[3];
        pc.SolutionState.Should().Be(SolutionState.Invalid);
        pr.SolutionState.Should().Be(SolutionState.Solved);

        // fixing c2 must render pc solved too
        _cell[2].Value = _symbols[3];
        pc.SolutionState.Should().Be(SolutionState.Solved);
        pr.SolutionState.Should().Be(SolutionState.Solved);

        // Clearing the central element brings both partitions back to open
        _cell[1].Value = _symbols.None;
        pc.SolutionState.Should().Be(SolutionState.Open);
        pr.SolutionState.Should().Be(SolutionState.Open);
    }
    
    [Fact]
    public void TestEmptyCells()
    {
        var ss = new SymbolSet("123");
        var c1 = new Cell(0, ss);
        var c2 = new Cell(1, ss);
        var c3 = new Cell(2, ss);
        var p = new Partition(0, PartitionType.Column, new List<Cell> { c1, c2, c3 }, ss);

        // all cells empty
        p.EmptyCells.Should().BeEquivalentTo(new[] { c1, c2, c3 });

        // two cells empty
        c2.Value = ss['1'];
        p.EmptyCells.Should().BeEquivalentTo(new[] { c1, c3 });

        // No cells empty
        c1.Value = ss['2'];
        c3.Value = ss['3'];
        p.EmptyCells.Should().BeEquivalentTo(Array.Empty<Cell>());
    }

    [Fact]
    public void TestMissingSymbols()
    {
        var ss = new SymbolSet("123");
        var c1 = new Cell(0, ss);
        var c2 = new Cell(1, ss);
        var c3 = new Cell(2, ss);
        var p = new Partition(0, PartitionType.Column, new List<Cell> { c1, c2, c3 }, ss);

        // all are missing
        p.MissingSymbols.Should().BeEquivalentTo(new Symbol[] { ss['1'], ss['2'], ss['3'] });

        // two cells empty
        c2.Value = ss['1'];
        p.MissingSymbols.Should().BeEquivalentTo(new Symbol[] { ss['2'], ss['3'] });

        // No cells empty
        c1.Value = ss['2'];
        c3.Value = ss['3'];
        p.MissingSymbols.Should().BeEquivalentTo(Array.Empty<Symbol>());
    }

    [Fact]
    public void TestEnumerator()
    {
        var ss = new SymbolSet("123");
        var c1 = new Cell(0, ss);
        var c2 = new Cell(1, ss);
        var c3 = new Cell(2, ss);
        var p = new Partition(0, PartitionType.Block, new List<Cell> { c1, c2, c3 }, ss);

        var lst = new List<Cell>();
        foreach (var cell in p)
            lst.Add(cell);

        lst.Should().BeEquivalentTo(new Cell[] { c1, c2, c3 });
    }

    [Fact]
    public void TestGetRestoreState()
    {
        var ss = new SymbolSet("123");
        var c1 = new Cell(0, ss);
        var c2 = new Cell(1, ss);
        var c3 = new Cell(2, ss);
        var p = new Partition(0, PartitionType.Block, new List<Cell> { c1, c2, c3 }, ss);
        p[0].Value = ss['1'];
        p[1].Value = ss['3'];

        var s = p.GetState();

        p[0].Value = ss.None;
        p[1].Value = ss['2'];
        p[2].Value = ss['1'];

        p.RestoreState(s);

        // cells are not part of the partition state, hence no accessible property is actually restored
        p.PresentSymbols.Should().BeEquivalentTo(new List<Symbol> { ss['1'], ss['2'] });
        p.MissingSymbols.Should().BeEquivalentTo(new List<Symbol> { ss['3'] });
    }

    [Fact]
    public void TestHiddenPairs()
    {
        var s = new Sudoku((3, 3));
        s.Assign(new List<string>
        {
            "4      1 ",
            " 3 8  5  ",
            "  6      ",
            "   2     ",
            "     7 6 ",
            " 9  5 3  ",
            "1      4 ",
            " 5 3  9  ",
            "  7  6  8"
        });

        var hiddenPairs = new List<CellSymbolPair>();
        s.AllPartitions.ToList().ForEach(p => hiddenPairs.AddRange(p.GetHiddenPairs()));

        hiddenPairs.Should().HaveCount(2);

        hiddenPairs[0].Cell1.Should().BeSameAs(s.Cell(6, 2));
        hiddenPairs[0].Symbol1.Should().Be(3);
        hiddenPairs[0].Cell2.Should().BeSameAs(s.Cell(8, 0));
        hiddenPairs[0].Symbol2.Should().Be(9);

        hiddenPairs[1].Cell1.Should().BeSameAs(s.Cell(6, 8));
        hiddenPairs[1].Symbol1.Should().Be(3);
        hiddenPairs[1].Cell2.Should().BeSameAs(s.Cell(8, 7));
        hiddenPairs[1].Symbol2.Should().Be(5);
    }
}
