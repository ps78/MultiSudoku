namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Empty rectangle. Inside a block all candidates for one symbol lie on a single row R
/// and a single column C of that block, while spanning at least two rows and two columns
/// (otherwise it is just a block-line interaction). Whichever cell of the block holds the
/// symbol, it lies on R or on C.
///
/// Combined with a conjugate pair on the same symbol this eliminates one candidate: take a
/// strong pair whose one end sits on R (outside the block); the cell where the line through
/// its other end crosses C cannot hold the symbol, because that would empty the block.
///
/// Geometry-scoped: the pattern is defined by the rows and columns crossing a single block,
/// so it is searched per grid and does not span the shared blocks of a MultiSudoku.
///
/// https://www.sudokuwiki.org/Empty_Rectangles
/// </summary>
public class EmptyRectangleStrategy() :
    StrategyBase("Empty rectangle", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 121,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        // Every rectangle tried asks every line of the grid for its strong pairs, so they are kept
        // for the pass: the board does not change until the elimination that ends it.
        var strongPairs = new Dictionary<Partition, SingleSymbolCellPair[]>();

        foreach (Sudoku subSudoku in sudoku)
            foreach (var block in subSudoku.Blocks)
                foreach (var group in block.GetCellsBySymbol(minCellCount: 2))
                {
                    var rows = group.Cells.Select(c => c.Row(subSudoku)).Distinct().ToArray();
                    var cols = group.Cells.Select(c => c.Col(subSudoku)).Distinct().ToArray();

                    // a genuine empty rectangle covers more than one line in each direction
                    if (rows.Length < 2 || cols.Length < 2)
                        continue;

                    foreach (var row in rows)
                        foreach (var col in cols)
                        {
                            // every candidate of the block must lie on the two chosen lines
                            if (!group.Cells.All(c => row.Contains(c) || col.Contains(c)))
                                continue;

                            if (Eliminate(subSudoku, block, group, row, col, strongPairs, ref updated) ||
                                Eliminate(subSudoku, block, group, col, row, strongPairs, ref updated))
                                return;
                        }
                }
    }

    /// <summary>
    /// Looks for a conjugate pair on <paramref name="symbol"/> with one end on
    /// <paramref name="hingeLine"/> and clears the candidate where the line through the
    /// other end crosses <paramref name="targetLine"/>.
    /// </summary>
    /// <param name="rectangle">The block's candidates for the symbol - the empty rectangle the
    /// technique is named after. Not needed to eliminate, but it is the premise.</param>
    private bool Eliminate(Sudoku subSudoku, Partition block, SingleSymbolCellGroup rectangle,
                           Partition hingeLine, Partition targetLine,
                           Dictionary<Partition, SingleSymbolCellPair[]> strongPairs,
                           ref List<CellSymbolGroup> updated)
    {
        var symbol = rectangle.Symbol;

        foreach (var part in subSudoku.GetPartitions(targetLine.Type))
            foreach (var strongPair in StrongPairs(part, strongPairs).Where(sp => sp.Symbol == symbol))
                foreach (var (end, other) in new[] { (strongPair.Cell1, strongPair.Cell2),
                                                     (strongPair.Cell2, strongPair.Cell1) })
                {
                    if (!hingeLine.Contains(end) || block.Contains(end))
                        continue;

                    var target = targetLine
                        .Intersect(other.Partition(hingeLine.Type, subSudoku))
                        .FirstOrDefault();

                    if (target == null || target == end || target == other ||
                        block.Contains(target) || !target[symbol])
                        continue;

                    int mark = updated.Count;
                    target.PencilMarks.Clear(symbol);
                    updated.Add((target, [symbol]));

                    Report(new PatternInstance(this)
                    {
                        Cells =
                        [
                            .. rectangle.Cells.Select(c => new CellNote(c, EvidenceRole.Pattern,
                                   "the block's candidates")),
                            new(end, EvidenceRole.Pivot, "the link end on the hinge"),
                            new(other, EvidenceRole.Pincer, "the other end of the link"),
                        ],
                        Candidates =
                        [
                            .. rectangle.Cells.Select(c => new CandidateNote(c, symbol,
                                   EvidenceRole.Pattern)),
                            new(end, symbol, EvidenceRole.SetA),
                            new(other, symbol, EvidenceRole.SetA),
                        ],
                        Links = [new(end, other, symbol, LinkKind.Strong)],
                        Partitions =
                        [
                            new(block, EvidenceRole.Witness, "confines the symbol to two lines"),
                            new(hingeLine, EvidenceRole.SetA, "hinge"),
                            new(targetLine, EvidenceRole.SetB, "target line"),
                            new(part, EvidenceRole.Witness, "holds the strong link"),
                        ],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"{block.Name} puts {symbol.Value} on {hingeLine.Name} or "
                             + $"{targetLine.Name}. If {target.Name} took it, the block would have "
                             + $"nowhere left for it.",
                    });
                    return true;
                }

        return false;
    }

    private static SingleSymbolCellPair[] StrongPairs(Partition line,
                                                      Dictionary<Partition, SingleSymbolCellPair[]> known)
    {
        if (!known.TryGetValue(line, out var pairs))
            known[line] = pairs = [.. line.GetStrongPairs()];
        return pairs;
    }
}
