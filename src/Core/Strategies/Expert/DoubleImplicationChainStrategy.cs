namespace SudokuLib.Strategies.Expert;

/// <summary>
/// https://www.ahr-sudoku.de/solving.php/technic/Double%20Implication%20Chain
/// </summary>
public class DoubleImplicationChainStrategy() : 
    StrategyBase("Double implication chain", StrategyType.PencilMark, SolverStrategyLevel.Expert, 280,
                 true, false)
{
    /// <summary>
    /// Maximum number of chains the recursive search examines before it gives up. The search
    /// is exponential in the number of bi-value cells, of which a MultiSudoku has many, so
    /// the cap is what keeps a full solve bounded - as it does in XChainStrategy and
    /// RemotePairStrategy.
    /// </summary>
    public int MaxChains { get; set; } = 2000;

    private int _examined;

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // all cells with exactly two marks can be used for chains
        var cells = sudoku.Cells.Where(c => c.PencilMarks.CountSet == 2).ToArray();

        _examined = 0;
        FindChains(cells, DoubleChain.Empty, ref updated);
    } 

    private bool ApplyChain(DoubleChain chain, ref List<CellSymbolGroup> updated)
    {
        bool anyUpdates = false;
        int mark = updated.Count;
        for (int i = 0; i < chain.Length; i++)
        {
            var cell1 = chain.Cells[i];
            var cell2 = chain.Cells[(i + 1) % chain.Length];
            var linkSymbol = chain.Links[i];
            foreach (var partition in cell1.Partitions.Intersect(cell2.Partitions))
            {
                var toClear = partition.EmptyCells.Where(c => c != cell1 && c != cell2 && c[linkSymbol]);
                foreach (var cell in toClear)
                {
                    cell.PencilMarks.Clear(linkSymbol);
                    updated.Add((cell, [linkSymbol]));
                    anyUpdates = true;
                }
                // we abort once we found a chain that allow clearing candidates, 
                // as this might render all other chains obsolete
                if (anyUpdates)
                {
                    Report(new PatternInstance(this)
                    {
                        // the loop closes, so following it either way round forces the same thing;
                        // parity is what makes that visible
                        Cells = [.. chain.Cells.Select((c, k) => new CellNote(c,
                            k % 2 == 0 ? EvidenceRole.SetA : EvidenceRole.SetB))],
                        Candidates =
                        [
                            .. chain.Cells.SelectMany((c, k) => c.PencilMarks.GetMarksSet().Select(sym =>
                                new CandidateNote(c, sym,
                                    k % 2 == 0 ? EvidenceRole.SetA : EvidenceRole.SetB))),
                            new(cell1, linkSymbol, EvidenceRole.Pincer),
                            new(cell2, linkSymbol, EvidenceRole.Pincer),
                        ],
                        Links = [.. Enumerable.Range(0, chain.Length).Select(k =>
                            new CandidateLink(chain.Cells[k], chain.Cells[(k + 1) % chain.Length],
                                              chain.Links[k], LinkKind.Weak))],
                        Partitions = [new(partition, EvidenceRole.Witness, "holds both link cells")],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"The loop closes, so one of {cell1.Name} and {cell2.Name} is "
                             + $"{linkSymbol.Value} whichever way round it is followed.",
                    });
                    return true;
                }
            }
        }
        return false;
    }

    private void FindChains(Cell[] remainingCells, DoubleChain currentChain, ref List<CellSymbolGroup> updated)
    {
        if (_examined++ >= MaxChains)
            return;

        var closedChains = currentChain.CreateClosedChains().ToArray();

        if (closedChains.Length > 0)
        {
            foreach (var closedChain in closedChains)
                if (ApplyChain(closedChain, ref updated))
                    return;
        }
        
        foreach (var candidateLink in remainingCells)
        {
            if (updated.Count > 0)
                return;

            if (currentChain.Length == 1)
            {
                foreach (var linkSymbol in candidateLink.PencilMarks.GetMarksSet())
                {
                    if (updated.Count > 0)
                        return;
                    if (currentChain.TryAppend(candidateLink, out DoubleChain extendedChain, linkSymbol))
                        FindChains(remainingCells.Except([candidateLink]).ToArray(), extendedChain, ref updated);
                }
            }
            else if (currentChain.TryAppend(candidateLink, out DoubleChain extendedChain2))
            {
                FindChains(remainingCells.Except([candidateLink]).ToArray(), extendedChain2, ref updated);
            }
        }
    }
}
