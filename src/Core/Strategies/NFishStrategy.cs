namespace SudokuLib.Strategies;

/// <summary>
/// If in n rows (columns), a candidate only exists in the same n columns (rows), 
/// then all identical candidates in these columns (rows) can be cleared
/// Base for XWing (n=2), Swordfish (n=3), JellyFish (n=4)
/// </summary>
public abstract class NFishStrategy(int n, string name, SolverStrategyLevel level, int priority,
                                    bool onlyOneIteration) : 
    StrategyBase(name, StrategyType.PencilMark, level, priority, onlyOneIteration, false)
{
    public int N { get; init; } = n;

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
        {
            foreach (var partitionType in new PartitionType[] { PartitionType.Column, PartitionType.Row })
            {
                var perpendicular = partitionType.Perpendicular();
                var crossLines = subSudoku.GetPartitions(perpendicular).ToArray();
                bool masks = CandidateMask.Fits(crossLines.Length);

                // each group with the cross lines its cells are on, which is what a fish is made of
                var partitionGroup = subSudoku
                    .GetPartitions(partitionType)
                    .SelectMany(p => p.GetCellsBySymbol(minCellCount: 1, maxCellCount: N))
                    .Select(g => (Group: g, Crosses: masks ? CrossesOf(g, crossLines, perpendicular, subSudoku) : 0))
                    .GroupBy(g => g.Group.Symbol, g => g)
                    .Where(g => g.Count() >= N)
                    .ToArray();

                foreach (var group in partitionGroup)
                    foreach (var chosen in group.Combinations(N))
                    {
                        // the test below, on the masks: N base lines need exactly N cross lines
                        if (masks && CandidateMask.Count(chosen.Aggregate(0UL, (u, c) => u | c.Crosses)) != N)
                            continue;

                        var comb = Array.ConvertAll(chosen, c => c.Group);
                        var intersectionCells = comb.SelectMany(cb => cb.Cells).ToHashSet();
                        var crossParts = comb
                            .SelectMany(cb => cb.Cells)
                            .Select(c => c.Partition(perpendicular, subSudoku))
                            .ToHashSet();

                        if (crossParts.Count == N)
                        {
                            bool anyUpdates = false;
                            int mark = updated.Count;

                            foreach (var part in crossParts)
                                foreach (var cell in part)
                                    if (!intersectionCells.Contains(cell) && cell.PencilMarks[group.Key])
                                    {
                                        cell.PencilMarks.Clear(group.Key);
                                        updated.Add((cell, [group.Key]));
                                        anyUpdates = true;
                                    }

                            if (anyUpdates)
                            {
                                Report(new PatternInstance(this)
                                {
                                    Cells = [.. intersectionCells.Select(c =>
                                        new CellNote(c, EvidenceRole.Pattern))],
                                    Candidates = [.. intersectionCells.Select(c =>
                                        new CandidateNote(c, group.Key, EvidenceRole.Pattern))],
                                    Partitions =
                                    [
                                        // the base lines are what GetCellsBySymbol was asked; they
                                        // ride along on the group so they are still nameable here
                                        .. comb.Where(cb => cb.Partition is not null)
                                               .Select(cb => new PartitionNote(cb.Partition!,
                                                   EvidenceRole.SetA, "base line")),
                                        .. crossParts.Select(p => new PartitionNote(p,
                                               EvidenceRole.SetB, "cover line")),
                                    ],
                                    Eliminations = [.. updated.Skip(mark)],
                                    Note = $"{group.Key.Value} is confined to {N} "
                                         + $"{(perpendicular == PartitionType.Row ? "rows" : "columns")} "
                                         + $"across these {N} lines, so it fills them exactly.",
                                });
                                return;
                            }
                        }
                    }
            }
        }
    }

    /// <summary>
    /// The cross lines the group's cells lie on, as a mask over <paramref name="crossLines"/>.
    /// </summary>
    private static ulong CrossesOf(SingleSymbolCellGroup group, Partition[] crossLines,
                                   PartitionType perpendicular, Sudoku subSudoku)
    {
        ulong crosses = 0;
        foreach (var cell in group.Cells)
            crosses |= CandidateMask.Bit(Array.IndexOf(crossLines, cell.Partition(perpendicular, subSudoku)));
        return crosses;
    }
}
