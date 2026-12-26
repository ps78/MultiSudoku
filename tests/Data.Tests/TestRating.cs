namespace SudokuLib.Data.Tests;

public class TestRating
{
    /// <summary>
    /// The labels the old file names carried, now derived from the numbers beside them. The corpus
    /// on disk still uses this vocabulary — <c>5CrossSudoku_004_expert+.txt</c> — so reproducing it
    /// exactly is what lets an import compare the stored label with a fresh rating and see which of
    /// the two is wrong.
    /// </summary>
    [Theory]
    [InlineData(true, SolverStrategyLevel.Expert, 0, "expert")]
    [InlineData(true, SolverStrategyLevel.Expert, 3, "expert+")]
    [InlineData(true, SolverStrategyLevel.Intermediate, 0, "intermediate")]
    [InlineData(true, SolverStrategyLevel.Beginner, 1, "beginner+")]
    [InlineData(false, SolverStrategyLevel.Expert, 0, "machine")]
    [InlineData(false, SolverStrategyLevel.Undefined, 7, "machine")]
    public void TestTheLabelReproducesTheOldFileNameVocabulary(
        bool solved,
        SolverStrategyLevel level,
        int backtracks,
        string expected)
    {
        var rating = new Rating
        {
            EngineVersion = "1.0.0",
            CatalogueHash = "abc",
            Solved = solved,
            MaxLevel = level,
            BacktrackCount = backtracks
        };

        rating.Label.Should().Be(expected);
    }

    [Fact]
    public void TestAnUnsolvedPuzzleIsMachineWhateverLevelItReached()
    {
        var rating = new Rating
        {
            EngineVersion = "1.0.0",
            CatalogueHash = "abc",
            Solved = false,
            MaxLevel = SolverStrategyLevel.Advanced,
            BacktrackCount = 0
        };

        rating.Label.Should().Be("machine");
    }
}
