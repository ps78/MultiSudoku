namespace SudokuLib.Tests;

public static class TestingExtensions
{
    public static void ShouldHaveMarks(this Cell cell, IEnumerable<int> marks)
    {
        if (cell.Sudokus.Any())
            cell.PencilMarks
                .GetMarksSet()
                .Should()
                .BeEquivalentTo(marks.Select(i => cell.Sudokus.First().Symbols[i]));
    }
}

