namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// XY-Wing (also called Y-Wing). A bi-value pivot cell {x,y} sees two bi-value pincer
/// cells {x,z} and {y,z}. Whichever of its two candidates the pivot takes, one of the
/// pincers is forced to z, so z can be removed from every cell that sees both pincers.
///
/// Partition-scoped: the pattern is expressed only through shared partitions, so it also
/// finds wings spanning the overlapping grids of a MultiSudoku.
///
/// https://www.sudokuwiki.org/Y_Wing_Strategy
/// </summary>
public class XYWingStrategy() :
    StrategyBase("XY-Wing", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 159,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        var biValueCells = sudoku.Cells.Where(c => c.PencilMarks.CountSet == 2).ToArray();

        foreach (var pivot in biValueCells)
        {
            var pivotSymbols = pivot.PencilMarks.GetMarksSet();
            var seen = biValueCells.Where(c => c.Sees(pivot)).ToArray();

            // one pincer must hold x but not y, the other y but not x
            foreach (var (x, y) in new[] { (pivotSymbols[0], pivotSymbols[1]),
                                           (pivotSymbols[1], pivotSymbols[0]) })
                foreach (var pincer1 in seen.Where(c => c[x] && !c[y]))
                {
                    // the second candidate of the first pincer is the one to eliminate
                    Symbol z = pincer1.PencilMarks.GetMarksSet().First(s => s != x);

                    foreach (var pincer2 in seen.Where(c => c[y] && !c[x] && c[z]))
                    {
                        var targets = new[] { pincer1, pincer2 }.CommonPeers(z);

                        int mark = updated.Count;

                        foreach (var cell in targets)
                        {
                            cell.PencilMarks.Clear(z);
                            updated.Add((cell, [z]));
                        }

                        if (targets.Length > 0)
                        {
                            Report(new PatternInstance(this)
                            {
                                Cells =
                                [
                                    new(pivot, EvidenceRole.Pivot),
                                    new(pincer1, EvidenceRole.Pincer),
                                    new(pincer2, EvidenceRole.Pincer),
                                ],
                                Candidates =
                                [
                                    new(pivot, x, EvidenceRole.Pattern),
                                    new(pivot, y, EvidenceRole.Pattern),
                                    new(pincer1, x, EvidenceRole.Pattern),
                                    new(pincer2, y, EvidenceRole.Pattern),
                                    new(pincer1, z, EvidenceRole.Extra, "forced if the pivot takes x"),
                                    new(pincer2, z, EvidenceRole.Extra, "forced if the pivot takes y"),
                                ],
                                Links =
                                [
                                    new(pivot, x, pincer1, x, LinkKind.Weak),
                                    new(pivot, y, pincer2, y, LinkKind.Weak),
                                ],
                                Eliminations = [.. updated.Skip(mark)],
                                Note = $"{pivot.Name} is {x.Value} or {y.Value}. Either way one pincer is "
                                     + $"forced to {z.Value}, so nothing seeing both pincers can be it.",
                            });
                            return;
                        }
                    }
                }
        }
    }
}
