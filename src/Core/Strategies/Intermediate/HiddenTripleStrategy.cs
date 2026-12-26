namespace SudokuLib.Strategies.Intermediate;

/// <summary>
/// Looks for triples of candidate symbols (pencil marks) that occur in only three cells
/// within a partition in triples. All other marks in these cells can be cleared and
/// in all associated partitions all marks of the triple can be cleared
/// https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Triple
/// </summary>
public class HiddenTripleStrategy() : 
    StrategyBase("Hidden triple", StrategyType.PencilMark, SolverStrategyLevel.Intermediate, 100,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // not flattened with SelectMany: the partition the subset is hidden in is the argument,
        // and it has to still be in scope where the evidence is reported
        foreach (var part in sudoku.Partitions)
            foreach (var triple in part.GetHiddenTriples())
            {
                bool anyUpdates = false;
                int mark = updated.Count;

                foreach (var cell in triple.Cells)
                {
                    var cleared = cell.PencilMarks.ClearAllBut(triple.Symbols);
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
                        Cells = [.. triple.Cells.Select(c => new CellNote(c, EvidenceRole.Pattern))],
                        Candidates = [.. triple.Cells.SelectMany(c =>
                            triple.Symbols.Where(s => c[s]).Select(s =>
                                new CandidateNote(c, s, EvidenceRole.Pattern)))],
                        Partitions = [new(part, EvidenceRole.Witness, "holds them nowhere else")],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"{string.Join(", ", triple.Symbols.Select(s => s.Value))} fit "
                             + $"nowhere else in {part.Name}, so nothing else fits in these cells.",
                    });
                    return;
                }
            }
    } 
}
