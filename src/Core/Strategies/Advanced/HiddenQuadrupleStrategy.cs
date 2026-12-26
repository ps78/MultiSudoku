namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Looks for quadruples of candidate symbols (pencil marks) that occur in only four cells
/// within a partition in quadruples. All other marks in these cells can be cleared and
/// in all associated partitions all marks of the quadruple can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Quadruple
///
/// HoDoKu scores this 150, along with the 2-string kite, the W-wing and simple colouring. Four
/// techniques cannot share a score, so the block runs 151-154 and this one sits at the end of it,
/// leaving 150 to the swordfish that HoDoKu actually puts there.
/// </summary>
public class HiddenQuadrupleStrategy() : 
    StrategyBase("Hidden quadruple", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 154, 
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // not flattened with SelectMany: the partition the subset is hidden in is the argument,
        // and it has to still be in scope where the evidence is reported
        foreach (var part in sudoku.Partitions)
            foreach (var quad in part.GetHiddenQuadruples())
            {
                bool anyUpdates = false;
                int mark = updated.Count;

                foreach (var cell in quad.Cells)
                {
                    var cleared = cell.PencilMarks.ClearAllBut(quad.Symbols);
                    if (cleared.Length > 0)
                    {
                        updated.Add(new CellSymbolGroup(cell, cleared));
                        anyUpdates = true;
                    }
                }

                if (anyUpdates)
                {
                    Report(new PatternInstance(this)
                    {
                        Cells = [.. quad.Cells.Select(c => new CellNote(c, EvidenceRole.Pattern))],
                        Candidates = [.. quad.Cells.SelectMany(c =>
                            quad.Symbols.Where(s => c[s]).Select(s =>
                                new CandidateNote(c, s, EvidenceRole.Pattern)))],
                        Partitions = [new(part, EvidenceRole.Witness, "holds them nowhere else")],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"{string.Join(" and ", quad.Symbols.Select(s => s.Value))} fit "
                             + $"nowhere else in {part.Name}, so nothing else fits in these cells.",
                    });
                    return;
                }
            }
    } 
}
