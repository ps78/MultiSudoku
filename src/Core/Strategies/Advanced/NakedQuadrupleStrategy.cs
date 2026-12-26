namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Looks for quadruples of candidate symbols (pencil marks) that occur in the same 
/// four cells within a partition, where there are no other candidate in these cells.
/// Then, all identical symbols can be cleared from any partition that contains
/// all cells
/// https://www.ahr-sudoku.de/solving.php/technic/Naked%20Quadruple
///
/// Scored 122, HoDoKu's 120 nudged off the turbot fish and the empty rectangle, which keeps the
/// naked subsets on their ladder: pair 60, triple 80, quadruple 120. It was 131, which broke the
/// ladder and pushed the technique over the 130 boundary into Advanced.
/// </summary>
public class NakedQuadrupleStrategy() : 
    StrategyBase("Naked quadruple", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 122,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (var part in sudoku.Partitions)
            foreach (var quad in part.GetNakedQuadruples())
            {
                bool anyUpdate = false;
                int mark = updated.Count;

                // clear the candidates from all other cells in the partition
                foreach (var cell in part.Except(quad.Cells))
                {
                    var cleared = cell.PencilMarks.Clear(quad.Symbols);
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
                        Cells = [.. quad.Cells.Select(c => new CellNote(c, EvidenceRole.Pattern))],
                        Candidates = [.. quad.Cells.SelectMany(c =>
                            quad.Symbols.Where(s => c[s]).Select(s =>
                                new CandidateNote(c, s, EvidenceRole.Pattern)))],
                        Partitions = [new(part, EvidenceRole.Witness)],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"{string.Join(", ", quad.Cells.Select(c => c.Name))} hold nothing but "
                             + $"{string.Join(", ", quad.Symbols.Select(s => s.Value))}, which are "
                             + $"therefore used up in {part.Name}.",
                    });
                    return;
                }
            }
    } 
}
