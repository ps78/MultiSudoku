namespace SudokuLib.Strategies.Intermediate;

/// <summary>
/// If all candidates of a specific symbol within a block occur in a 
/// single row/column, then all candidates outside the block an the same
/// row/column can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/Block-Line%20Interaction
/// </summary>
public class BlockLineInteractionStrategy() : 
    StrategyBase("Block-line interaction", StrategyType.PencilMark, SolverStrategyLevel.Intermediate, 50, 
                 true, false)
{    
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Intersection isec in sudoku.SelectMany(s => s.Intersections.Where(i => i.Count > 1)))
        {
            // what the block holds only on the line
            var marksToClear = isec.ConfinedWithin(isec.Block);

            bool anyUpdates = false;
            int mark = updated.Count;

            if (marksToClear.Length > 0)
            {
                foreach (var cell in isec.RowCol.Except(isec.Block))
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
                        new(isec.Block, EvidenceRole.SetA, "holds the symbol only on the line"),
                        new(isec.RowCol, EvidenceRole.SetB, "loses it outside the block"),
                    ],
                    Eliminations = [.. updated.Skip(mark)],
                    Note = $"In {isec.Block.Name}, "
                         + $"{string.Join(", ", marksToClear.Select(s => s.Value))} can only go on "
                         + $"{isec.RowCol.Name}, so it is used up there.",
                });
                return;
            }
        }
    } 
}
