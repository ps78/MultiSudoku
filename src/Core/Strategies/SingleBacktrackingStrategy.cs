namespace SudokuLib.Strategies;

/// <summary>
/// Takes a cell with only two candidates and assumes one is true, then 
/// tries to solve the Sudoku. Then assumes the other candidate is
/// true and also tries do solve the Sudoku. If exactly one attempt is
/// successful, the candidate can be set
/// 
/// TODO: this class does not work for a Sudoku that is part of a MultiSudoku, 
/// because the GetState()/RestoreState() ignore cells outside of the selected
/// Sudoku
/// </summary>
public class SingleBacktrackingStrategy(IEnumerable<ISolverStrategy> strategies) : 
    MetaStrategy("Single backtracking", strategies, 1000, true)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        var twoSymbolCells = sudoku.Cells.Where(c => c.PencilMarks.CountSet == 2);

        foreach (var cell in twoSymbolCells)
        {
            // Two whole trial solves per candidate cell, and on a large figure there are hundreds
            // of those, so a solve being abandoned has to be able to leave off here as well as
            // between passes.
            Cancellation.ThrowIfCancellationRequested();

            var symbols = new SymbolPair(cell.PencilMarks.GetMarksSet());
            var save = sudoku.GetState();

            // set the first symbol and try to solve
            cell.Value = symbols.Symbol1;
            bool success1 = TrySolve(sudoku);
            sudoku.RestoreState(save);

            // set the second symbol and try to solve
            cell.Value = symbols.Symbol2;
            bool success2 = TrySolve(sudoku);
            sudoku.RestoreState(save);

            if (success1 ^ success2)
            {
                if (success1 && !success2)
                    cell.Value = symbols.Symbol1;
                else if (!success1 && success2)
                    cell.Value = symbols.Symbol2;
                
                updated.Add((cell, []));
                return;
            }
        }
    }

    private bool TrySolve(MultiSudoku sudoku)
    {
        while(true)
        {
            Cancellation.ThrowIfCancellationRequested();

            var iterationUpdates = new List<CellSymbolGroup>();
            foreach (var strategy in Strategies)
            {
                var newUpdates = sudoku.Apply(strategy).ToArray();
                
                if (sudoku.SolutionState != SolutionState.Open)
                {
                    return (sudoku.SolutionState == SolutionState.Solved);
                }

                // move to the next strategy only if this one was not successful
                // if we could progress with the solution, we go back to the easiest strategy
                if (newUpdates.Length != 0)
                {
                    if (strategy.Level > MaxStrategyLevel)
                        MaxStrategyLevel = strategy.Level;

                    iterationUpdates.AddRange(newUpdates);
                    break;
                }
            }
            if (iterationUpdates.Count == 0)
            {
                return (sudoku.SolutionState == SolutionState.Solved);
            }
        }
    }
}
