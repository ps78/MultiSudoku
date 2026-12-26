namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// https://www.ahr-sudoku.de/solving.php/technic/Remote%20Pair
/// </summary>
public class RemotePairStrategy() : 
    StrategyBase("Remote pair", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 110,
                 true, false)
{
    /// <summary>
    /// Maximum number of chains that the recursive algorithms looks for
    /// </summary>
    public int MaxChains { get; set; } = 2000;

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (var subSudoku in sudoku)
        {
            // get all cells with 2 candidates and group by symbol pair
            var cellGroups = subSudoku.EmptyCells
                .Where(c => c.PencilMarks.CountSet == 2)
                .Select(c => new SingleCellSymbolPair(c, c.PencilMarks))
                .GroupBy(x => x.SymbolPair);

            // for each symbol pair that has at least 3 cells, try to build chains
            foreach (var group in cellGroups.Where(g => g.Count() >= 3))
            {
                var symbols = group.Key;
                var cells = group.Select(g => g.Cell).ToArray();

                // get all cells that also contain the same symbol pairs and more symbols
                // those could be affected by the chain
                var potentiallyAffectedCells = subSudoku.EmptyCells
                    .Where(c => c[symbols.Symbol1] && c[symbols.Symbol2] && c.PencilMarks.CountSet > 2)
                    .ToArray();

                foreach (var startCell in cells)
                {
                    var remainingCells = cells.Except([startCell]).ToArray();
                    foreach (var chain in ConstructRecursive([startCell], remainingCells))
                    {
                        var affectedCells = GetAffectedCells(chain, potentiallyAffectedCells);
                        if (affectedCells.Count > 0)
                        {
                            int mark = updated.Count;

                            foreach (var cell in affectedCells)
                            {
                                var cleared = cell.PencilMarks.Clear(symbols.Symbols);
                                updated.Add((cell, cleared));
                            }

                            Report(new PatternInstance(this)
                            {
                                // the chain alternates, so its parity is the whole argument: the
                                // even cells take one symbol and the odd cells the other
                                Cells = [.. chain.Select((c, i) => new CellNote(c,
                                    i % 2 == 0 ? EvidenceRole.SetA : EvidenceRole.SetB))],
                                Candidates = [.. chain.SelectMany((c, i) => symbols.Symbols.Select(sym =>
                                    new CandidateNote(c, sym,
                                        i % 2 == 0 ? EvidenceRole.SetA : EvidenceRole.SetB)))],
                                Links = [.. chain.Zip(chain.Skip(1), (a, b) =>
                                    new CandidateLink(a, b, symbols.Symbol1, LinkKind.Weak))],
                                Eliminations = [.. updated.Skip(mark)],
                                Note = $"Every cell of the chain holds only {symbols.Symbol1.Value} and "
                                     + $"{symbols.Symbol2.Value} and sees the next, so the two symbols "
                                     + $"alternate along it.",
                            });
                            return;
                        }
                    }
                }
            }
        }
    } 

    private static IEnumerable<Cell[]> ConstructRecursive(Cell[] currentChain, Cell[] remainingCells)
    {
        foreach (var cell in remainingCells)
        {
            if (currentChain[^1].Partitions.Intersect(cell.Partitions).Any())
            {
                // chains must contain at least 3 cells
                if (currentChain.Length >= 2)
                {
                    yield return [.. currentChain, cell];
                }

                // recursion if there are cells left
                var cellsLeft = remainingCells.Except([cell]).ToArray();
                if (cellsLeft.Length > 0)
                {
                    foreach (var chain in ConstructRecursive([.. currentChain, cell], cellsLeft))
                    {
                        yield return chain;
                    }
                }
            }
        }
    }

    /// <summary>
    /// returns all cells in potentiallyAffectedCells that are in an intersection of 
    /// two partitions of cells in chain with even/odd index
    /// </summary>
    private static List<Cell> GetAffectedCells(Cell[] chain, Cell[] potentiallyAffectedCells)
    {
        var evenPartitions = new HashSet<Partition>();
        for (int i = 0; i < chain.Length; i += 2)
            foreach (var part in chain[i].Partitions)
                evenPartitions.Add(part);

        var oddPartitions = new HashSet<Partition>();
        for (int i = 1; i < chain.Length; i += 2) 
            foreach (var part in chain[i].Partitions)
                oddPartitions.Add(part);

        var evenCells = evenPartitions.SelectMany(p => p).Distinct().ToHashSet();
        var oddCells = oddPartitions.SelectMany(p => p).Distinct().ToHashSet();

        var result = new List<Cell>();
        foreach (var cell in potentiallyAffectedCells)
            if (evenCells.Contains(cell) && oddCells.Contains(cell))
                result.Add(cell);

        return result;
    }
}