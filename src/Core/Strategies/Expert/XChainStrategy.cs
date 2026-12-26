namespace SudokuLib.Strategies.Expert;

/// <summary>
/// https://www.ahr-sudoku.de/solving.php/technic/X-Chain
/// </summary>
public class XChainStrategy() : 
    StrategyBase("X-Chain", StrategyType.PencilMark, SolverStrategyLevel.Expert, 260,
                 true, false)
{
    /// <summary>
    /// Maximum number of chains that the recursive algorithms looks for
    /// </summary>
    public int MaxChains { get; set; } = 2000;

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
        {
            // all cells with exactly two marks can be used for chains
            var strongPairGroups = subSudoku.AllPartitions
                                        .SelectMany(p => p.GetStrongPairs())
                                        .Distinct()
                                        .GroupBy(p => p.Symbol);

            // generate all possible chains
            HashSet<SingleChain> chains = [];
            foreach (var pairGroup in strongPairGroups)
            {
                FindChains(ref chains, [.. pairGroup], SingleChain.Empty);
            }

            // Foreach chain check for each pairCell no in the chain, if it is
            // in exclusive influence
            foreach (var chain in chains)
            {
                var cellCandidates = subSudoku.EmptyCells
                    .Where(c => !chain.Contains(c) && c.PencilMarks[chain.SharedSymbol]).ToArray();

                int mark = updated.Count;

                foreach (var cell in cellCandidates.Where(chain.IsUnderExclusiveInfluence))
                {
                    cell.PencilMarks[chain.SharedSymbol] = false;
                    updated.Add((cell, [chain.SharedSymbol]));
                }

                if (updated.Count > 0)
                {
                    var cells = chain.Cells;
                    var symbol = chain.SharedSymbol;

                    Report(new PatternInstance(this)
                    {
                        Cells =
                        [
                            .. cells.Select((c, i) => new CellNote(c,
                                i == 0 || i == cells.Count - 1
                                    ? EvidenceRole.Pincer
                                    : EvidenceRole.Pattern)),
                        ],
                        Candidates = [.. cells.Select((c, i) => new CandidateNote(c, symbol,
                            i % 2 == 0 ? EvidenceRole.SetA : EvidenceRole.SetB))],
                        Links = [.. cells.Zip(cells.Skip(1), (a, b) =>
                            new CandidateLink(a, b, symbol, LinkKind.Strong))],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"Consecutive cells of the chain are the only two places for "
                             + $"{symbol.Value} in a house, so the symbol alternates along it and "
                             + $"one of the two colours is entirely {symbol.Value}.",
                    });
                    return;
                }
            }
        }
    } 

    private void FindChains(ref HashSet<SingleChain> chains, SingleSymbolCellPair[] remainingCellPairs, 
                            SingleChain currentChain)
    {
        if (chains.Count >= MaxChains)
            return;

        SingleSymbolCellPair[] usablePairs;
        usablePairs = remainingCellPairs.Where(currentChain.CanAppend).ToArray();

        // Add chain if it is longer than 3 elements
        if (usablePairs.Length == 0)
        {
            if (currentChain.Length >= 3)
                chains.Add(currentChain);
        }
        // continue extending the chain
        else
        {
            foreach (var candidateLink in usablePairs)
                if (currentChain.TryAppend(candidateLink, out SingleChain extendedChain))
                    FindChains(ref chains, remainingCellPairs.Except([candidateLink]).ToArray(), extendedChain);
        }
    }
}
