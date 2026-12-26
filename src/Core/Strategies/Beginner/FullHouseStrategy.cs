namespace SudokuLib.Strategies.Beginner;

/// <summary>
/// Only one field in a partition is missing a value
/// https://www.ahr-sudoku.de/solving.php/technic/Full%20House
/// </summary>
public class FullHouseStrategy() : 
    StrategyBase("Full house", StrategyType.Cell, SolverStrategyLevel.Beginner, 4, 
                 false, false)
{    
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (var part in sudoku.Partitions)
        {
            // the partition's one empty cell, if it has exactly one; counted rather than listed,
            // because this is asked of every partition and nearly always the answer is no
            Cell? only = null;
            int empty = 0;
            for (int k = 0; k < part.Count && empty < 2; k++)
                if (part[k].Empty)
                {
                    only = part[k];
                    empty++;
                }

            if (empty == 1 && only is not null)
            {
                var marks = only.ToArray();
                if (marks.Length == 1)
                {
                    // capture before assigning: the setter clears the cell's marks
                    var cell = only;
                    var symbol = marks[0];

                    cell.Value = symbol;
                    updated.Add((cell, []));

                    Report(new PatternInstance(this)
                    {
                        Cells = [new(cell, EvidenceRole.Placed)],
                        Candidates = [new(cell, symbol, EvidenceRole.Placed)],
                        Partitions = [new(part, EvidenceRole.Witness, "one empty cell left")],
                        Placements = [new(cell, symbol)],
                        Note = $"{part.Name} is missing only {symbol.Value}.",
                    });
                    return;
                }
            }
        }
    } 
}
