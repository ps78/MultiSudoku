namespace SudokuLib.Tests;

public class TestPencilMarks
{
    private readonly SymbolSet _symbols;
    private readonly Sudoku _sudoku;

    private readonly Cell _cell;

    public TestPencilMarks()
    {
        _symbols = new SymbolSet(4);
        _sudoku = new Sudoku((2, 2), "0000000000000000", _symbols);
        _cell = _sudoku.Cells.First();
    }

    [Fact]
    public void PencilMarks_ShouldSupportCopyConstructor()
    {
        var pm = new PencilMarks(_cell, _symbols, [true, false, false, true]);

        var pmCopy = new PencilMarks(pm);

        pmCopy.Cell.Should().BeSameAs(_cell);
        pmCopy[1].Should().BeTrue();
        pmCopy[2].Should().BeFalse();
        pmCopy[3].Should().BeFalse();
        pmCopy[4].Should().BeTrue();
    }

    [Fact]
    public void PencilMarks_ShouldInitializeWithFalse()
    {
        var pm = new PencilMarks(_cell, _symbols, false);

        pm.Cell.Should().BeSameAs(_cell);
        pm.Count.Should().Be(_symbols.Count);
        pm.CountSet.Should().Be(0);
        pm[1].Should().BeFalse();
        pm[2].Should().BeFalse();
        pm[3].Should().BeFalse();
        pm[4].Should().BeFalse();
        
    }

    [Fact]
    public void PencilMarks_ShouldInitializeWithTrue()
    {
        var pm = new PencilMarks(_cell, _symbols, true);
        pm.Count.Should().Be(_symbols.Count);
        pm.CountSet.Should().Be(_symbols.Count);
        pm[1].Should().BeTrue();
        pm[2].Should().BeTrue();
        pm[3].Should().BeTrue();
        pm[4].Should().BeTrue();
    }

    [Fact]
    public void PencilMarks_ShouldInitilizeWithArray()
    {
        var pm = new PencilMarks(_cell, _symbols, [ true, false, true, false ]);
        pm.Count.Should().Be(_symbols.Count);
        pm.CountSet.Should().Be(2);
        pm[1].Should().Be(true);
        pm[2].Should().Be(false);
        pm[3].Should().Be(true);
        pm[4].Should().Be(false);
    }

    [Fact]
    public void PencilMarks_ShouldBeAccessibleByIndex()
    {
        var pm = new PencilMarks(_cell, _symbols, false);
        pm[1] = true;
        pm[2] = true;
        pm[3] = true;
        pm[4] = true;
        pm[1].Should().Be(true);
        pm[2].Should().Be(true);
        pm[3].Should().Be(true);
        pm[4].Should().Be(true);
        new Action(() => pm[0] = true).Should().Throw<IndexOutOfRangeException>();
        new Action(() => pm[5] = true).Should().Throw<IndexOutOfRangeException>();
    }

    [Fact]
    public void PencilMarks_ShouldBeAccessibleBySymbol()
    {
        var pm = new PencilMarks(_cell, _symbols, [false, true, false, true]);
        pm[_symbols[1]].Should().Be(false);
        pm[_symbols[2]].Should().Be(true);
        pm[_symbols[3]].Should().Be(false);
        pm[_symbols[4]].Should().Be(true);
    }

    [Fact]
    public void PencilMarks_ShouldCreateCorrectCounterArray()
    {
        var pm = new PencilMarks(_cell, _symbols, false);
        
        var arr = pm.NewCounterArray();

        arr.Should().HaveCount(_symbols.Count + 1);
        for (int i = 1; i <= _symbols.Count; i++)
            arr[i].Should().Be(0);
    }

    [Fact]
    public void PencilMarks_ShouldAllBeClearedWithClearAll()
    {
        var pm = new PencilMarks(_cell, _symbols, true);
        pm.ClearAll();
        pm.CountSet.Should().Be(0);
    }

    [Fact]
    public void PencilMarks_ShouldAllButSomeBeClearedWithClearAllBut()
    {
        var pm = new PencilMarks(_cell, _symbols, true);
        pm.ClearAllBut([_symbols[2]]);

        pm.CountSet.Should().Be(1);
        
        pm[1].Should().BeFalse();
        pm[2].Should().BeTrue();
        pm[3].Should().BeFalse();
        pm[4].Should().BeFalse();
    }

    [Fact]
    public void PencilMarks_ShouldAllBeSetWithSetAll()
    {
        var pm = new PencilMarks(_cell, _symbols, false);
        pm.SetAll();
        pm.CountSet.Should().Be(_symbols.Count);
    }

    [Fact]
    public void PencilMarks_ShouldSupportMultiSet()
    {
        var pm = new PencilMarks(_cell, _symbols, false);
        pm.Set([_symbols[1], _symbols[3]]);
        pm.CountSet.Should().Be(2);
        pm[1].Should().Be(true);
        pm[2].Should().Be(false);
        pm[3].Should().Be(true);
        pm[4].Should().Be(false);
    }

    [Fact]
    public void PencilMarks_ShouldSupportMultiClear()
    {
        var pm = new PencilMarks(_cell, _symbols, true);
        pm.Clear([_symbols[1], _symbols[3]]);
        pm.CountSet.Should().Be(2);
        pm[1].Should().Be(false);
        pm[2].Should().Be(true);
        pm[3].Should().Be(false);
        pm[4].Should().Be(true);
    }

    [Fact]
    public void PencilMarks_ShouldReturnArrayOfSetMarks()
    {
        var pm = new PencilMarks(_cell, _symbols, false);
        pm[1] = true;
        pm[4] = true;

        Symbol[] m = pm.GetMarksSet();
        m.Length.Should().Be(2);
        m[0].Should().Be(_symbols[1]);
        m[1].Should().Be(_symbols[4]);
    }

    [Fact]
    public void PencilMarks_ShouldReturnArrayOfClearedMarks()
    {
        var pm = new PencilMarks(_cell, _symbols, true);
        pm[1] = false;
        pm[4] = false;

        Symbol[] m = pm.GetMarksCleared();
        m.Length.Should().Be(2);
        m[0].Should().Be(_symbols[1]);
        m[1].Should().Be(_symbols[4]);
    }

    [Fact]
    public void PencilMarks_ShouldClearMarkBySymbol()
    {
        var pm = new PencilMarks(_cell, _symbols, true);

        pm.Clear(_symbols[2]);

        pm.CountSet.Should().Be(_symbols.Count-1);
        pm[_symbols[2]].Should().BeFalse();
    }

    [Fact]
    public void PencilMarks_ShouldBeAbleToRestoreState()
    {
        var pm = new PencilMarks(_cell, _symbols, [true, false, true, false]);

        var state = pm.GetState();

        // flip all states and restore previous state
        for (int i = 1; i <= _symbols.Count; i++)
            pm[i] = !pm[i];

        pm.RestoreState(state);

        pm[1].Should().BeTrue();
        pm[2].Should().BeFalse();
        pm[3].Should().BeTrue();
        pm[4].Should().BeFalse();
    }

    [Fact]
    public void PencilMarks_ShouldGenerateStateFromString()
    {
        var pm = new PencilMarks(_cell, _symbols);

        IPencilMarkState state = pm.StateFromString("14");

        pm.RestoreState(state);
        pm[1].Should().BeTrue();
        pm[2].Should().BeFalse();
        pm[3].Should().BeFalse();
        pm[4].Should().BeTrue();
    }

    [Fact]
    public void PencilMarks_ShouldSupportContentEquals()
    {
        var pm1 = new PencilMarks(_cell, _symbols, [true, false, true, false]);
        var pm2 = new PencilMarks(_cell, _symbols, [true, false, true, false]);
        var pm3 = new PencilMarks(_cell, _symbols, [false, true, false, true]);

        pm1.ContentEquals(pm2).Should().BeTrue();
        pm1.ContentEquals(pm3).Should().BeFalse();
    }

    [Fact]
    public void PencilMarks_ShouldSupportEnumeration()
    {
        var pm = new PencilMarks(_cell, _symbols, [true, false, true, false]);
        
        List<Symbol> setSymbols = new();
        foreach (var s in pm)
            setSymbols.Add(s);

        setSymbols.Should().HaveCount(2);
        setSymbols[0].Should().Be(_symbols[1]);
        setSymbols[1].Should().Be(_symbols[3]);
    }
}
