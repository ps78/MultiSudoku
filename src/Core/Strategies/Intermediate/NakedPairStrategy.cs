namespace SudokuLib.Strategies.Intermediate;

/// <summary>
/// Looks for pairs of candidate symbols (pencil marks) that occur in the same 
/// two cells within a partition, where there are no other candidate in these cells.
/// Then, all identical symbols can be cleared from any partition that contains
/// both cells
/// https://www.ahr-sudoku.de/solving.php/technic/Naked%20Pair
/// </summary>
public class NakedPairStrategy() : 
    StrategyBase("Naked pair", StrategyType.PencilMark, SolverStrategyLevel.Intermediate, 60, 
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (var part in sudoku.Partitions)
            foreach (var pair in part.GetNakedPairs())
            {
                bool anyUpdate = false;
                int mark = updated.Count;

                // clear the candidates from all other cells in the partition
                foreach (var cell in part.Except(pair.Cells))
                {
                    var cleared = cell.PencilMarks.Clear(pair.Symbols);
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
                        Cells = [.. pair.Cells.Select(c => new CellNote(c, EvidenceRole.Pattern))],
                        Candidates = [.. pair.Cells.SelectMany(c =>
                            pair.Symbols.Where(s => c[s]).Select(s =>
                                new CandidateNote(c, s, EvidenceRole.Pattern)))],
                        Partitions = [new(part, EvidenceRole.Witness)],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"{string.Join(", ", pair.Cells.Select(c => c.Name))} hold nothing but "
                             + $"{string.Join(", ", pair.Symbols.Select(s => s.Value))}, which are "
                             + $"therefore used up in {part.Name}.",
                    });
                    return;
                }
            }
    } 
}
