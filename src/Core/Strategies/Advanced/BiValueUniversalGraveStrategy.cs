namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// If all but one empty fields contain exactly two candidates — none fewer, none more —
/// and one contain exactly 3, then this strategy can be applied.
/// If one of the 3 candidates in the field appears 3 times in each 
/// of its partitions, it must be set as the solution in the cell, 
/// as it makes the solution unique
/// https://www.ahr-sudoku.de/solving.php/technic/Bivalue%20Universal%20Grave
/// </summary>
public class BiValueUniversalGraveStrategy() :
     StrategyBase("Bi-value universal grave", StrategyType.Cell, SolverStrategyLevel.Advanced, 107, 
                  true, true)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
        {
            // Every empty cell but one has exactly two candidates, or there is no grave. A cell
            // down to one is a single waiting to be written, and while it waits the argument does
            // not hold: this used to place a wrong value on such a board. The solver never saw it,
            // because the naked single is cheaper and fires first — only something applying this
            // technique on its own does.
            if (subSudoku.EmptyCells.Any(c => c.PencilMarks.CountSet is < 2 or > 3))
                return;

            var twoMarkCells = subSudoku.EmptyCells.Where(c => c.PencilMarks.CountSet == 2);
            var threeMarkCells = subSudoku.EmptyCells.Where(c => c.PencilMarks.CountSet == 3).ToArray();

            if (twoMarkCells.Any() && threeMarkCells.Length == 1)
            {
                var cell = threeMarkCells[0];
                var parts = cell.Partitions.ToArray();
                foreach (var symbol in cell.PencilMarks.GetMarksSet())
                {
                    int countTriples = 0;
                    foreach (var part in parts)
                        if (part.Count(c => c[symbol]) == 3)
                            countTriples++;

                    if (countTriples == 3)
                    {
                        // the whole board is the premise here, which is not a diagram - so the
                        // evidence is the odd cell, its houses, and where the symbol appears in
                        // them three times. Recorded before the assignment, which wipes the marks.
                        PatternInstance? evidence = null;
                        if (Evidence is not null)
                            evidence = new PatternInstance(this)
                            {
                                Cells = [new(cell, EvidenceRole.Placed, "the only cell with three candidates")],
                                Candidates =
                                [
                                    new(cell, symbol, EvidenceRole.Placed),
                                    .. parts.SelectMany(p => p.Where(c => c != cell && c[symbol])
                                        .Select(c => new CandidateNote(c, symbol, EvidenceRole.Witness,
                                            "the third occurrence"))),
                                ],
                                Partitions = [.. parts.Select(p => new PartitionNote(p, EvidenceRole.Witness,
                                    $"holds {symbol.Value} three times"))],
                                Placements = [new(cell, symbol)],
                                Note = $"Every empty cell but {cell.Name} has two candidates. Taking anything "
                                     + $"other than {symbol.Value} here would leave a grid with two solutions.",
                            };

                        updated.Add((cell, []));
                        cell.Value = symbol;

                        if (evidence is not null)
                            Report(evidence);
                        return;
                    }
                }
            }
        }
    }
} 
