namespace SudokuLib.Tests;

/// <summary>
/// Tests over what a solve is worth, rather than over what it did.
///
/// The rating used to be one thing — the hardest technique level the solve needed — and these pin
/// the numbers that replaced it: that the deductions are counted per firing rather than per changed
/// cell, that effort can raise a level and never lowers one, and above all that measuring how many
/// ways forward a position offered does not change the solve it was measuring.
/// </summary>
public class TestSolveMetrics
{
    #region Shared

    /// <summary>The first OpenSudoku "easy" puzzle: singles all the way down.</summary>
    private const string _easy =
        "379000014060010070080009005435007000090040020000800436900700080040080050850000249";

    /// <summary>
    /// An SE 11.90 puzzle from the players' forum list. The whole catalogue proves one thing about
    /// it — a contradiction chain eliminating one candidate — and then has nothing left, so the
    /// solve stops 58 cells short.
    /// </summary>
    private const string _beyond =
        "000000001000023045005100200002500010060002700800090000004200007030006000900080000";

    /// <summary>
    /// The fourth OpenSudoku "very hard" puzzle. Needs an advanced technique, and takes nine
    /// deductions in a row that place nothing.
    /// </summary>
    private const string _grind =
        "003405600020306080050070009010000903005109700206000010800050090060903040009608100";

    private static (HumanStrategy Strategy, MultiSudoku Sudoku) Solve(string values, bool measureOptions = false)
    {
        var sudoku = new Sudoku((3, 3), values).AsMultiSudoku();
        var strategy = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: true, measureOptions);

        sudoku.Apply(strategy);

        return (strategy, sudoku);
    }

    private static SolveMetrics Measure(string values, bool measureOptions = false) =>
        SolveMetrics.From(Solve(values, measureOptions).Strategy);

    #endregion
    #region Tests

    [Fact]
    public void TestMeasuringTheWaysForwardDoesNotChangeTheSolve()
    {
        // The count rewinds the board with GetState/RestoreState and offers the same position to
        // every technique in the band. If that rewind were not exact, a rating would depend on
        // whether anyone was watching — which would make both answers worthless.
        var (plain, plainSudoku) = Solve(_grind);
        var (measured, measuredSudoku) = Solve(_grind, measureOptions: true);

        measuredSudoku.AsString('0').Should().Be(plainSudoku.AsString('0'));

        var before = SolveMetrics.From(plain);
        var after = SolveMetrics.From(measured);

        after.Should().BeEquivalentTo(before, o => o
            .Excluding(m => m.MeanOptions)
            .Excluding(m => m.MinOptions)
            .Excluding(m => m.ForcedStepCount));
    }

    [Fact]
    public void TestTheWaysForwardAreAbsentUnlessMeasured()
    {
        var unmeasured = Measure(_easy);

        unmeasured.MeanOptions.Should().BeNull("nothing counted them");
        unmeasured.MinOptions.Should().BeNull();
        unmeasured.ForcedStepCount.Should().BeNull();

        var measured = Measure(_easy, measureOptions: true);

        measured.MeanOptions.Should().NotBeNull();
        measured.MinOptions.Should().BeGreaterThan(0, "the step being measured is itself a way forward");
        measured.ForcedStepCount.Should().NotBeNull();
    }

    [Fact]
    public void TestBeingDownToOneWayForwardIsCountedConsistently()
    {
        // This used to read 0 for _easy and say something about it: a solve that never leaves the
        // player with a single move to find. It no longer does, and the reason is worth knowing —
        // the count is taken over the techniques in the *same band* as the one that fired, so what
        // it measures moves when the band edges do. The beginner band is now the three singles
        // where it was seven techniques, and an easy puzzle solved entirely inside it is regularly
        // down to one move because there is only one kind of move to be down to. See the remark on
        // SolveMetrics.ForcedStepCount.
        //
        // So what is pinned here is the arithmetic rather than a characterisation: a forced step is
        // a position that offered one way forward, which is exactly what MinOptions reports.
        foreach (var metrics in new[] { Measure(_easy, measureOptions: true),
                                        Measure(_grind, measureOptions: true) })
        {
            metrics.ForcedStepCount.Should().BeLessThanOrEqualTo(metrics.DeductionCount,
                "a position cannot be forced more than once");

            if (metrics.ForcedStepCount > 0)
                metrics.MinOptions.Should().Be(1, "a forced step is a position with one way forward");
            else
                metrics.MinOptions.Should().BeGreaterThan(1);
        }
    }

    [Fact]
    public void TestDeductionsAreCountedPerFiringNotPerChangedCell()
    {
        var (strategy, _) = Solve(_grind);
        var metrics = SolveMetrics.From(strategy);

        metrics.DeductionCount.Should().Be(strategy.Steps.Count);
        metrics.DeductionCount.Should().BeLessThan(strategy.Path.Count,
            "one firing changes several cells, and scoring the cells would weigh a technique by its blast radius");

        metrics.TotalScore.Should().Be(strategy.Steps.Sum(s => s.Strategy.Priority));
        metrics.MaxScore.Should().Be(strategy.Steps.Max(s => s.Strategy.Priority));
    }

    [Fact]
    public void TestAPlacementIsAppliedOncePerValueAndAnEliminationOncePerStep()
    {
        var (strategy, _) = Solve(_grind);
        var applications = strategy.CountApplications();

        foreach (var (name, uses) in applications)
        {
            var steps = strategy.Steps.Where(s => s.Strategy.Name == name).ToList();
            int expected = steps[0].Strategy.Type == StrategyType.Cell ? steps.Sum(s => s.ChangeCount) : steps.Count;

            uses.Should().Be(expected, name);
        }

        applications.Keys.Should().BeEquivalentTo(strategy.Steps.Select(s => s.Strategy.Name).Distinct());

        // the grind is the puzzle where the difference shows: a run of singles is one step placing
        // many values, and an elimination clears several cells in one go
        applications.Values.Sum().Should().NotBe(strategy.Steps.Count);
        applications.Values.Sum().Should().NotBe(strategy.Path.Count);
    }

    [Fact]
    public void TestEffortCanRaiseTheLevelButNeverLowersIt()
    {
        // Effort may only ever raise a level: a puzzle that needs an expert technique is expert
        // however gentle the rest of it was, and the old rating was silent rather than wrong.
        foreach (string values in new[] { _easy, _grind, _beyond })
        {
            var m = Measure(values);
            ((int)m.Level).Should().BeGreaterThanOrEqualTo((int)m.MaxLevel);
        }
    }

    [Fact]
    public void TestEffortDoesNotPromoteOutOfTheBandItsTechniquesEarned()
    {
        // Each ceiling is its band's dearest technique, so a solve cannot average more than its
        // own band charges. This grind used to be promoted from advanced to expert by effort alone,
        // at a time when the ceilings were 7, 12 and 30 and the beginner band ran to a score of 70.
        // Both of those were tuned numbers; a tuned ceiling can contradict the band beneath it, and
        // for the beginner band that meant calling a puzzle intermediate although a player needed
        // no pencil marks for a single move of it.
        var metrics = Measure(_grind);

        metrics.MaxLevel.Should().Be(SolverStrategyLevel.Advanced,
            "the hardest technique it needs is an advanced one");
        metrics.Level.Should().Be(SolverStrategyLevel.Advanced,
            "and its mean move costs less than the dearest advanced technique, so nothing promotes it");
        metrics.Effort.Should().BeLessThanOrEqualTo(SolveMetrics.AdvancedCeiling);
    }

    [Fact]
    public void TestAMarklessSolveIsAlwaysCalledBeginner()
    {
        // The guarantee the beginner band exists to make. Its dearest technique is the hidden
        // single at 14 and BeginnerCeiling is 14, so no mix of full houses, cross-hatches and
        // hidden singles can average its way out of the band it was solved in.
        var metrics = Measure(_easy);

        metrics.MaxLevel.Should().Be(SolverStrategyLevel.Beginner);
        metrics.Level.Should().Be(SolverStrategyLevel.Beginner);

        SolveMetrics.BeginnerCeiling.Should().Be(new HiddenSingleStrategy().Priority,
            "the ceiling is the band's dearest technique, not a tuned number");
    }

    [Fact]
    public void TestEffortIsTheMeanScoreOfADeduction()
    {
        var metrics = Measure(_grind);

        metrics.Effort.Should().BeApproximately(
            (double)metrics.TotalScore / metrics.DeductionCount, 1e-9);

        // dividing by the deductions is what makes the number comparable between a 9x9 and a
        // 5-cross, where the raw total is five times larger for the same kind of puzzle
        Measure(_easy).Effort.Should().BeLessThan(metrics.Effort);
    }

    [Fact]
    public void TestTheOpeningAndTheFirstPlacementAreReported()
    {
        var metrics = Measure(_grind);

        metrics.FirstMoveScore.Should().BeGreaterThan(0, "the solve opened with something");
        metrics.FirstPlacementScore.Should().BeGreaterThanOrEqualTo(metrics.FirstMoveScore,
            "reaching a placement takes at least the move that opened the solve");
        metrics.FirstPlacementScore.Should().BeLessThanOrEqualTo(metrics.MaxScore,
            "and never more than the hardest technique the whole solve needed");
    }

    [Fact]
    public void TestALongStretchWithoutAPlacementIsCounted()
    {
        Measure(_easy).LongestEliminationRun.Should().Be(0, "every deduction places a value");
        Measure(_grind).LongestEliminationRun.Should().BeGreaterThan(1,
            "there is a stretch where the grid appears not to move");
    }

    /// <summary>
    /// The reason this is measured at all: what a solve <i>cost</i> cannot order the solves that
    /// did not finish, because it only counts the deductions that happened.
    /// </summary>
    [Fact]
    public void TestHowFarTheSolveGotIsRecorded()
    {
        Measure(_easy).CellsLeft.Should().Be(0, "it finished");
        Measure(_grind).CellsLeft.Should().Be(0, "it finished too, the hard way");

        var beyond = Measure(_beyond);

        beyond.CellsLeft.Should().Be(58, "23 clues, and the catalogue placed nothing");
        beyond.DeductionCount.Should().Be(1, "one contradiction chain, and then nothing applies");
    }

    /// <summary>
    /// And the reason a large constant would not have done instead: within the unfinished solves
    /// the total runs the wrong way, so no constant added to it can put them in order.
    /// </summary>
    [Fact]
    public void TestWhatAnUnfinishedSolveCostSaysHowFarItGotRatherThanHowHardItWas()
    {
        var beyond = Measure(_beyond);
        var easy = Measure(_easy);

        // 500 for one contradiction chain, against an easy puzzle's whole solve
        beyond.TotalScore.Should().BeLessThan(easy.TotalScore * 3,
            "the total of a solve that stopped at once is small, whatever the puzzle");

        // the fates are what tell them apart, and how far each got
        beyond.CellsLeft.Should().BeGreaterThan(easy.CellsLeft);
    }

    [Fact]
    public void TestASolveThatDeducedNothingMeasuresNothing()
    {
        // a solved grid has nothing left to deduce, so the solve makes no steps at all
        var metrics = Measure("534678912672195348198342567859761423426853791713924856961537284287419635345286179");

        metrics.DeductionCount.Should().Be(0);
        metrics.TotalScore.Should().Be(0);
        metrics.Effort.Should().Be(0);
        metrics.CellsLeft.Should().Be(0, "a solved grid has nothing left, deductions or not");
        metrics.Level.Should().Be(SolverStrategyLevel.Undefined, "an unmeasured puzzle is not a beginner one");
    }

    #endregion
}
