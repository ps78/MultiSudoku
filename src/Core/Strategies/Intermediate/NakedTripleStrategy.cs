namespace SudokuLib.Strategies.Intermediate;

/// <summary>
/// Looks for triples of candidate symbols (pencil marks) that occur in the same 
/// three cells within a partition, where there are no other candidate in these cells.
/// Then, all identical symbols can be cleared from any partition that contains
/// all cells
/// https://www.ahr-sudoku.de/solving.php/technic/Naked%20Triple
/// </summary>
public class NakedTripleStrategy() : 
    StrategyBase("Naked triple", StrategyType.PencilMark, SolverStrategyLevel.Intermediate, 80,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (var part in sudoku.Partitions)
            foreach (var triple in part.GetNakedTriples())
            {
                bool anyUpdate = false;
                int mark = updated.Count;

                // clear the candidates from all other cells in the partition
                foreach (var cell in part.Except(triple.Cells))
                {
                    var cleared = cell.PencilMarks.Clear(triple.Symbols);
                    if (cleared.Length > 0)
                    {
                        updated.Add((cell, cleared));
                        anyUpdate = true;
                    }
                }

                if (anyUpdate)
                {
                    Report(new PatternInstance(this)
                    {
                        Cells = [.. triple.Cells.Select(c => new CellNote(c, EvidenceRole.Pattern))],
                        Candidates = [.. triple.Cells.SelectMany(c =>
                            triple.Symbols.Where(s => c[s]).Select(s =>
                                new CandidateNote(c, s, EvidenceRole.Pattern)))],
                        Partitions = [new(part, EvidenceRole.Witness)],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"{string.Join(", ", triple.Cells.Select(c => c.Name))} hold nothing but "
                             + $"{string.Join(", ", triple.Symbols.Select(s => s.Value))}, which are "
                             + $"therefore used up in {part.Name}.",
                    });
                    return;
                }
            }
    } 
}
