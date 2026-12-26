namespace SudokuLib.Tests;

/// <summary>
/// Abandoning a human solve part-way through.
///
/// Every other caller in the application wants a solve that finished — a rating is written from
/// one, and a measurement stopped halfway says nothing about a puzzle. The exception is a
/// generating run being stopped, which is throwing the answer away regardless: before the token
/// reached the solve, pressing Stop on a 52-grid figure meant waiting out however much of the
/// current measurement was left, and that is minutes rather than the moment it looks like.
///
/// What has to hold is that the token is read often enough to matter, and that it reaches the whole
/// catalogue rather than only the loop at the top of it.
/// </summary>
public class TestCancellableSolve
{
    #region Shared

    /// <summary>
    /// The fourth OpenSudoku "very hard" puzzle: hard enough that the solve is a sequence of
    /// deductions rather than one pass of singles.
    /// </summary>
    private const string _grind =
        "003405600020306080050070009010000903005109700206000010800050090060903040009608100";

    private static MultiSudoku Puzzle() => new Sudoku((3, 3), _grind).AsMultiSudoku();

    #endregion
    #region Tests

    [Fact]
    public void TestASolveWithNothingSetRunsToTheEndAsBefore()
    {
        // The default is CancellationToken.None, so nothing that does not ask for this pays for it
        // beyond a flag read per pass. This is the baseline the two tests below are against.
        var sudoku = Puzzle();

        sudoku.Apply(new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true));

        sudoku.SolutionState.Should().Be(SolutionState.Solved);
    }

    [Fact]
    public void TestACancelledSolveLeavesOffRatherThanFinishing()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var sudoku = Puzzle();
        var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true)
        {
            Cancellation = cancellation.Token
        };

        var solve = () => sudoku.Apply(strategy);

        solve.Should().Throw<OperationCanceledException>();
        sudoku.SolutionState.Should().NotBe(SolutionState.Solved);
    }

    [Fact]
    public void TestTheTokenReachesTheTechniquesAndNotOnlyTheLoopOverThem()
    {
        // The one that matters for how prompt a stop is. A token read only by the meta strategy is
        // read once per pass over the catalogue, and a pass is the thing that takes the time; the
        // techniques underneath have to see it too. Backtracking is checked by name because it is
        // the dearest of them and is built over its own copy of the list.
        using var cancellation = new CancellationTokenSource();

        var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true)
        {
            Cancellation = cancellation.Token
        };

        var techniques = strategy.Strategies.OfType<StrategyBase>().ToArray();

        techniques.Should().NotBeEmpty();
        techniques.Should().OnlyContain(t => t.Cancellation == cancellation.Token);

        var backtracking = techniques.OfType<SingleBacktrackingStrategy>().Single();

        backtracking.Strategies.OfType<StrategyBase>().Should()
            .OnlyContain(t => t.Cancellation == cancellation.Token,
                         "the trial solves inside backtracking are where a large figure spends its time");
    }

    #endregion
}
