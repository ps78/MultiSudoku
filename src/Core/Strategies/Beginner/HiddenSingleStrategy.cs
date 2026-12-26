namespace SudokuLib.Strategies.Beginner;

/// <summary>
/// Looks for symbols that can only occur in a single cell within 
/// the partition
/// https://www.ahr-sudoku.de/solving.php/technic/Hidden%20Single
/// </summary>
public class HiddenSingleStrategy() : 
    StrategyBase("Hidden single", StrategyType.Cell, SolverStrategyLevel.Beginner, 14, 
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // not flattened with SelectMany: the partition *is* the argument here, and it has to
        // still be in scope where the evidence is reported
        foreach (var part in sudoku.Partitions)
            if (part.TryGetFirstHiddenSingle(out var single))
            {
                var (cell, symbol) = single;

                cell.Value = symbol;
                updated.Add(new CellSymbolGroup(cell, []));

                Report(new PatternInstance(this)
                {
                    Cells = [new(cell, EvidenceRole.Placed)],
                    Candidates = [new(cell, symbol, EvidenceRole.Placed)],
                    Partitions = [new(part, EvidenceRole.Witness, "the only place left for the symbol")],
                    Placements = [single],
                    Note = $"{symbol.Value} fits nowhere else in {part.Name}.",
                });
                return;
            }
    }
}
