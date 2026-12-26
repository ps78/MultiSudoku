namespace SudokuLib.Strategies.Intermediate;

/// <summary>
/// Looks for pairs of candidate symbols (pencil marks) that occur in only two cells
/// within a partition in pairs. All other marks in these cells can be cleared and
/// in all associated partitions all marks of the pair can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Pair
/// </summary>
public class HiddenPairStrategy() : 
    StrategyBase("Hidden pair", StrategyType.PencilMark, SolverStrategyLevel.Intermediate, 70,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // not flattened with SelectMany: the partition the subset is hidden in is the argument,
        // and it has to still be in scope where the evidence is reported
        foreach (var part in sudoku.Partitions)
            foreach (var pair in part.GetHiddenPairs())
            {
                bool anyUpdates = false;
                int mark = updated.Count;

                foreach (var cell in pair.Cells)
                {
                    var cleared = cell.PencilMarks.ClearAllBut(pair.Symbols);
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
                        Cells = [.. pair.Cells.Select(c => new CellNote(c, EvidenceRole.Pattern))],
                        Candidates = [.. pair.Cells.SelectMany(c =>
                            pair.Symbols.Where(s => c[s]).Select(s =>
                                new CandidateNote(c, s, EvidenceRole.Pattern)))],
                        Partitions = [new(part, EvidenceRole.Witness, "holds them nowhere else")],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"{string.Join(" and ", pair.Symbols.Select(s => s.Value))} fit "
                             + $"nowhere else in {part.Name}, so nothing else fits in these cells.",
                    });
                    return;
                }
            }
    } 
}
