namespace SudokuLib.Tests;

/// <summary>
/// Tests for the evidence side channel — the premise a technique argued from, reported alongside
/// the changes it made.
///
/// The load-bearing property is the first test's: attaching a sink must not change a single
/// deduction. Evidence is collected on the same code path the solver runs on every position of
/// every puzzle, so a strategy that computes its premise slightly differently from the pattern it
/// actually used would be both a wrong explanation and a live risk to the solver.
/// </summary>
public class TestEvidence
{
    #region Shared

    private const string Puzzle =
        "000490007269157348740360590010075000072631480000049700390586270085723000627914800";

    private static MultiSudoku Fresh() => new([new Sudoku((3, 3), Puzzle)], "");

    private static MultiSudoku Position(string values) => new([new Sudoku((3, 3), values)], "");

    /// <summary>
    /// Applies one strategy with a sink attached and returns what it reported.
    /// </summary>
    private static IReadOnlyList<PatternInstance> Collect(
        MultiSudoku sudoku, StrategyBase strategy, bool repeat = false)
    {
        var collector = new EvidenceCollector();
        strategy.Evidence = collector;
        sudoku.Apply(strategy, repeat);
        return collector.Instances;
    }

    #endregion
    #region Tests

    [Fact]
    public void TestCollectingEvidenceChangesNothing()
    {
        var quiet = Fresh();
        var watched = Fresh();

        var quietSolver = new HumanStrategy(SolverStrategyLevel.Expert, false);
        var watchedSolver = new HumanStrategy(SolverStrategyLevel.Expert, false);
        var collector = new EvidenceCollector();
        watchedSolver.Strategies.WithEvidence(collector);

        quiet.Apply(quietSolver, true);
        watched.Apply(watchedSolver, true);

        watched.ContentEquals(quiet).Should().BeTrue();
        watchedSolver.MaxStrategyLevel.Should().Be(quietSolver.MaxStrategyLevel);
        watchedSolver.Path.Count.Should().Be(quietSolver.Path.Count);
    }

    [Fact]
    public void TestNoSinkMeansNoReport()
    {
        var sudoku = Fresh();
        var strategy = new XWingStrategy();

        sudoku.Apply(strategy, true).Should().NotBeEmpty();

        strategy.Evidence.Should().BeNull();
    }

    [Fact]
    public void TestWithEvidenceAttachesToEveryStrategy()
    {
        var collector = new EvidenceCollector();

        var strategies = StrategyFactory.Create().WithEvidence(collector);

        strategies.Should().NotBeEmpty();
        strategies.OfType<StrategyBase>().Should().OnlyContain(s => s.Evidence == collector);
        strategies.Should().HaveCount(strategies.OfType<StrategyBase>().Count());
    }

    [Fact]
    public void TestNakedSingleReportsTheCellAndItsHouses()
    {
        var sudoku = Position("000000040002004001070050090003007000040060000600100800020000100850900060000080003");

        var instances = Collect(sudoku, new NakedSingleStrategy());

        var instance = instances.Should().ContainSingle().Subject;
        instance.Placements.Should().ContainSingle();
        instance.Cells.Should().ContainSingle().Which.Role.Should().Be(EvidenceRole.Placed);
        // the three houses that ruled everything else out are the argument
        instance.Partitions.Should().HaveCountGreaterThanOrEqualTo(3)
            .And.OnlyContain(p => p.Role == EvidenceRole.Witness);
        instance.Eliminations.Should().BeEmpty();
    }

    [Fact]
    public void TestHiddenSingleReportsThePartitionItIsHiddenIn()
    {
        var sudoku = Position("800000000000000000040891000060000040000500700403007050002034010300678002009002004");

        var instances = Collect(sudoku, new HiddenSingleStrategy());

        var instance = instances.Should().ContainSingle().Subject;
        var (cell, symbol) = instance.Placements.Should().ContainSingle().Subject;
        var witness = instance.Partitions.Should().ContainSingle().Subject;

        witness.Role.Should().Be(EvidenceRole.Witness);
        witness.Partition.Should().Contain(cell);
        // the claim the note makes: nowhere else in the house could take the symbol
        witness.Partition.Where(c => c != cell).Should().NotContain(c => c.Empty && c[symbol]);
    }

    [Fact]
    public void TestNakedPairReportsBothCellsAndTheirSharedHouse()
    {
        var sudoku = Position("006430000002670800030210069543006000219047006687103040970302000361084070025701000");

        var instances = Collect(sudoku, new NakedPairStrategy());

        var instance = instances.Should().ContainSingle().Subject;
        instance.Cells.Should().HaveCount(2).And.OnlyContain(c => c.Role == EvidenceRole.Pattern);
        instance.Candidates.Should().HaveCount(4).And.OnlyContain(c => c.Role == EvidenceRole.Pattern);
        instance.Eliminations.Should().NotBeEmpty();

        // the eliminations are elsewhere in the house the pattern cells share
        var house = instance.Partitions.Should().ContainSingle().Subject.Partition;
        var pattern = instance.Cells.Select(c => c.Cell).ToArray();
        instance.Eliminations.Should().OnlyContain(e => house.Contains(e.Cell) && !pattern.Contains(e.Cell));
    }

    /// <summary>
    /// The invariant that keeps every family honest at once: what a strategy reports having done
    /// is exactly what it did. A mistake in the mark/slice attribution shows up here as a step
    /// whose instances do not add up to its updates.
    /// </summary>
    [Theory]
    [InlineData("000000040002004001070050090003007000040060000600100800020000100850900060000080003")]
    [InlineData("800000000000000000040891000060000040000500700403007050002034010300678002009002004")]
    [InlineData("006430000002670800030210069543006000219047006687103040970302000361084070025701000")]
    [InlineData("000490007269157348740360590010075000072631480000049700390586270085723000627914800")]
    public void TestReportedInstancesAccountForEveryChange(string values)
    {
        var sudoku = Position(values);
        var collector = new EvidenceCollector();
        var strategies = StrategyFactory.Create().WithEvidence(collector);

        // drive the pipeline by hand, one technique at a time, so each step can be checked on its own
        while (true)
        {
            collector.Clear();
            ISolverStrategy? fired = null;
            List<CellSymbolGroup> updates = [];

            foreach (var strategy in strategies)
            {
                updates = sudoku.Apply(strategy);
                if (updates.Count > 0)
                {
                    fired = strategy;
                    break;
                }
            }

            if (fired is null)
                break;

            collector.Instances.Should().NotBeEmpty(
                $"{fired.Name} changed something without saying why");
            collector.Instances.Should().OnlyContain(i => i.Strategy == fired);

            var claimed = collector.Instances
                .SelectMany(i => i.Eliminations.Select(e => e.Cell)
                    .Concat(i.Placements.Select(pl => pl.Cell)))
                .ToHashSet();

            claimed.Should().BeEquivalentTo(updates.Select(u => u.Cell).ToHashSet(),
                $"{fired.Name} must attribute every cell it touched to the instance that touched it");
        }
    }

    #endregion
}
