namespace SudokuLib.Strategies.Intermediate;

/// <summary>
/// Looks for cells with a single pencil mark and converts to a the 
/// corresponding value
/// <para>
/// Intermediate rather than beginner, and scored 49 rather than HoDoKu's 4, because this app does
/// not keep pencil marks for the player: a board opens with none and the only way to fill them is
/// a keyboard shortcut with no on-screen control, so a phone player never has them. Verifying a
/// naked single without marks is easy; <b>finding</b> one is not, because nothing about a grid
/// says which cell is down to one candidate. Hidden singles are found by a directed scan, naked
/// singles only by testing cells one at a time. The beginner band is what a player can solve with
/// no marks at all, and this is the deduction that needs them.
/// </para>
/// <para>
/// It costs the band almost nothing. Measured over the four bundled OpenSudoku collections, all
/// 100 easy puzzles finish without a naked single, and only 42 of the 400 need one at all — the
/// 8 160 firings it used to record were an artefact of being scored cheapest and so tried first.
/// This is the one place the catalogue departs from HoDoKu's <i>ordering</i> rather than its
/// bands; see docs/engine.md.
/// </para>
/// https://www.ahr-sudoku.de/solving.php/technic/Naked%20Single
/// </summary>
public class NakedSingleStrategy() :
    StrategyBase("Naked single", StrategyType.Cell, SolverStrategyLevel.Intermediate, 49, true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // the first cell down to one candidate, walking the partitions in order: what the first of
        // their GetNakedSingles() would be, without building them
        foreach (var part in sudoku.Partitions)
            for (int k = 0; k < part.Count; k++)
            {
                if (part[k].PencilMarks.CountSet != 1)
                    continue;

                var cellSymbol = new CellSymbol(part[k], part[k].PencilMarks.GetMarksSet().First());
                var (cell, symbol) = cellSymbol;

                cell.Value = symbol;
                updated.Add((cell, [symbol]));

                Report(new PatternInstance(this)
                {
                    Cells = [new(cell, EvidenceRole.Placed)],
                    Candidates = [new(cell, symbol, EvidenceRole.Placed)],
                    // the argument is what the cell's own houses already contain, so they are the
                    // evidence even though the technique never looked at them one by one
                    Partitions = [.. cell.Partitions.Select(p =>
                        new PartitionNote(p, EvidenceRole.Witness, "rules out every other symbol"))],
                    Placements = [cellSymbol],
                    Note = $"Only {symbol.Value} is left for {cell.Name}.",
                });
                return;
            }
    }
}
