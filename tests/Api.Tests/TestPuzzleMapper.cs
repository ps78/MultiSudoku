namespace SudokuLib.Api.Tests;

public class TestPuzzleMapper
{
    private static MultiSudoku NewPuzzle() =>
        new(ProxyBuilder.BuildStandardMultiSudoku((3, 3)), new SymbolSet(9), "test");

    [Fact]
    public void TestStepsGroupConsecutiveEntriesFromOneStrategy()
    {
        var sudoku = NewPuzzle();
        ISolverStrategy a = new SudokuLib.Strategies.Intermediate.NakedSingleStrategy();
        ISolverStrategy b = new SudokuLib.Strategies.Beginner.HiddenSingleStrategy();

        // the core records one path entry per changed cell; entries that came from the same
        // strategy instance in a row are one deduction and must be reported as one step
        var path = new List<(CellSymbolGroup, ISolverStrategy)>
        {
            (new CellSymbolGroup(sudoku.Cells[0], [sudoku.Symbols[1]]), a),
            (new CellSymbolGroup(sudoku.Cells[1], [sudoku.Symbols[2]]), a),
            (new CellSymbolGroup(sudoku.Cells[2], [sudoku.Symbols[3]]), b),
            (new CellSymbolGroup(sudoku.Cells[3], [sudoku.Symbols[4]]), a),
        };

        var steps = PuzzleMapper.ToSteps(path);

        steps.Should().HaveCount(3);
        steps[0].Changes.Should().HaveCount(2);
        steps[0].Strategy.Should().Be(a.Name);
        steps[1].Changes.Should().HaveCount(1);
        steps[1].Strategy.Should().Be(b.Name);
        steps[2].Strategy.Should().Be(a.Name);

        // indices are contiguous, which the step inspector uses for selection
        steps.Select(s => s.Index).Should().Equal([0, 1, 2]);
    }

    [Fact]
    public void TestStepsOnAnEmptyPathAreEmpty()
    {
        PuzzleMapper.ToSteps([]).Should().BeEmpty();
    }

    [Fact]
    public void TestCellIdsMatchTheValueStringIndex()
    {
        var sudoku = NewPuzzle();
        sudoku.Cells[5].Value = sudoku.Symbols['7'];

        var dto = PuzzleMapper.ToDto(sudoku, "standard-9x9");

        // this identity is what lets the UI address a cell by one number everywhere
        dto.Values[5].Should().Be('7');
        dto.Cells!.Single(c => c.Id == 5).Value.Should().Be("7");
        dto.Givens.Should().Equal([5]);
    }

    [Fact]
    public void TestExplicitGivensOverrideTheDefault()
    {
        var sudoku = NewPuzzle();
        sudoku.Cells[0].Value = sudoku.Symbols['1'];
        sudoku.Cells[1].Value = sudoku.Symbols['2'];

        // the core cannot tell a clue from an entered answer, so the caller says which is which
        var dto = PuzzleMapper.ToDto(sudoku, "standard-9x9", givens: new HashSet<int> { 0 });

        dto.Givens.Should().Equal([0]);
        dto.Cells!.Single(c => c.Id == 0).Given.Should().BeTrue();
        dto.Cells!.Single(c => c.Id == 1).Given.Should().BeFalse();
    }

    [Fact]
    public void TestSkippingCellDetailKeepsTheValues()
    {
        var sudoku = NewPuzzle();

        var dto = PuzzleMapper.ToDto(sudoku, "standard-9x9", includeCells: false);

        dto.Cells.Should().BeNull();
        dto.Values.Should().HaveLength(81);
    }

    [Fact]
    public void TestBlankCharRoundTrips()
    {
        var sudoku = NewPuzzle();

        string values = PuzzleMapper.ToDto(sudoku, "standard-9x9").Values;

        values.Should().Be(new string(PuzzleMapper.BlankChar, 81));

        // whatever character is used for a blank must read back as an empty cell
        var reread = new MultiSudoku(sudoku.Proxy, sudoku.Symbols, values, "");
        reread.Cells.Should().OnlyContain(c => c.Empty);
    }
}
