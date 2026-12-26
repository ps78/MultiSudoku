namespace SudokuLib.Strategies.Intermediate;

/// <summary>
/// If all candidates of a specific symbol within a row/column occur in a 
/// single block, then all candidates outside the row/column in the same
/// block can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/Line-Block%20Interaction
/// </summary>
public class LineBlockInteractionStrategy() : 
    StrategyBase("Line-block interaction", StrategyType.PencilMark, SolverStrategyLevel.Intermediate, 51,
                 true, false)
{    
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
            foreach (var isec in subSudoku.Intersections.Where(i => i.Count > 1))
            {
                // what the line holds only in the block
                var marksToClear = isec.ConfinedWithin(isec.RowCol);

                bool anyUpdates = false;
                int mark = updated.Count;

                if (marksToClear.Length > 0)
                {
                    foreach (var cell in isec.Block.Except(isec.RowCol))
                    {
                        var cleared = cell.PencilMarks.Clear(marksToClear);
                        if (cleared.Length > 0)
                        {
                            updated.Add(new CellSymbolGroup(cell, cleared));
                            anyUpdates = true;
                        }
                    }
                }

                if (anyUpdates)
                {
                    Report(new PatternInstance(this)
                    {
                        Cells = [.. isec.Cells.Select(c => new CellNote(c, EvidenceRole.Pattern))],
                        Candidates = [.. isec.Cells.SelectMany(c =>
                            marksToClear.Where(s => c[s]).Select(s =>
                                new CandidateNote(c, s, EvidenceRole.Pattern)))],
                        Partitions =
                        [
                            new(isec.RowCol, EvidenceRole.SetA, "holds the symbol only in the block"),
                            new(isec.Block, EvidenceRole.SetB, "loses it off the line"),
                        ],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"On {isec.RowCol.Name}, "
                             + $"{string.Join(", ", marksToClear.Select(s => s.Value))} can only go in "
                             + $"{isec.Block.Name}, so it is used up there.",
                    });
                    return;
                }
            }
    } 
}
