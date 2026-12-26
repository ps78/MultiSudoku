namespace SudokuLib.Strategies.Expert;

/// <summary>
/// XY-Chain. A sequence of bi-value cells c1 = {z,a1}, c2 = {a1,a2}, ... , cn = {an-1,z}
/// where consecutive cells see each other. If c1 is not z it is a1, which forces c2 to a2,
/// and so on down to cn = z. So z sits at one end of the chain or the other, and every cell
/// seeing both ends loses it.
///
/// The search runs over (cell, forced symbol) states rather than over cell sequences, which
/// keeps it linear in the number of bi-value cells. Chains of three cells are left to
/// <see cref="Advanced.XYWingStrategy"/>, which finds exactly those.
///
/// Partition-scoped: works across the overlapping grids of a MultiSudoku.
///
/// https://www.sudokuwiki.org/XY_Chains
/// </summary>
public class XYChainStrategy() :
    StrategyBase("XY-Chain", StrategyType.PencilMark, SolverStrategyLevel.Expert, 261,
                 true, false)
{
    /// <summary>
    /// Shortest chain the strategy reports. Shorter ones are XY-Wings or naked pairs.
    /// </summary>
    public int MinLength { get; set; } = 4;

    /// <summary>
    /// Longest chain the strategy follows, as a bound on what a human would still trace
    /// </summary>
    public int MaxLength { get; set; } = 12;

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        var biValueCells = sudoku.Cells.Where(c => c.PencilMarks.CountSet == 2).ToArray();
        var peers = biValueCells.ToDictionary(c => c, c => biValueCells.Where(c.Sees).ToArray());

        // The search runs over (cell, forced symbol) states and never builds a chain, so there is
        // nothing to draw at the elimination but the two endpoints. This remembers how each state
        // was reached, so the chain can be walked back out - and it is allocated only when someone
        // is listening, because the search is exponential in the worst case.
        Dictionary<(Cell, Symbol), (Cell, Symbol)>? cameFrom =
            Evidence is null ? null : [];

        foreach (var start in biValueCells)
        {
            var symbols = start.PencilMarks.GetMarksSet();

            // z is the candidate the chain is about, the other one starts the links
            foreach (var (z, first) in new[] { (symbols[0], symbols[1]), (symbols[1], symbols[0]) })
            {
                var seen = new HashSet<(Cell, Symbol)> { (start, first) };
                var queue = new Queue<(Cell Cell, Symbol Forced, int Length)>();
                queue.Enqueue((start, first, 1));
                cameFrom?.Clear();

                while (queue.Count > 0)
                {
                    var (cell, forced, length) = queue.Dequeue();

                    if (forced == z && length >= MinLength &&
                        Eliminate(start, cell, z, Trace(cameFrom, (cell, forced)), ref updated))
                        return;

                    if (length >= MaxLength)
                        continue;

                    foreach (var next in peers[cell].Where(p => p[forced]))
                    {
                        Symbol nextForced = next.PencilMarks.GetMarksSet().First(s => s != forced);
                        if (seen.Add((next, nextForced)))
                        {
                            if (cameFrom is not null)
                                cameFrom[(next, nextForced)] = (cell, forced);
                            queue.Enqueue((next, nextForced, length + 1));
                        }
                    }
                }
            }
        }
    }

    /// <param name="chain">The states from the start of the chain to <paramref name="end"/>, or
    /// empty when evidence is not being collected.</param>
    private bool Eliminate(Cell start, Cell end, Symbol symbol,
                           IReadOnlyList<(Cell Cell, Symbol Forced)> chain,
                           ref List<CellSymbolGroup> updated)
    {
        var targets = new[] { start, end }.CommonPeers(symbol);

        if (targets.Length == 0)
            return false;

        // a cell seeing both ends can be a chain cell itself, and clearing the symbol from it can
        // leave it with a single candidate - so the chain has to be described before it is cut
        PatternInstance? evidence = null;
        if (Evidence is not null)
            evidence = new PatternInstance(this)
            {
                Cells = [.. chain.Select((node, i) => new CellNote(node.Cell,
                    i == 0 || i == chain.Count - 1 ? EvidenceRole.Pincer : EvidenceRole.Pattern))],
                Candidates =
                [
                    // what each cell is forced to if the chain's first cell is not the symbol,
                    // and the candidate that forces it
                    .. chain.Select(node => new CandidateNote(node.Cell, node.Forced, EvidenceRole.SetA)),
                    .. chain.Select(node => new CandidateNote(node.Cell,
                           node.Cell.PencilMarks.GetMarksSet().First(sym => sym != node.Forced),
                           EvidenceRole.SetB)),
                    new(start, symbol, EvidenceRole.Extra, "one end or the other holds it"),
                    new(end, symbol, EvidenceRole.Extra, "one end or the other holds it"),
                ],
                Links =
                [
                    // between cells the link is weak (they see each other); inside a bi-value cell
                    // it is strong (exactly one of its two candidates is true)
                    .. chain.Zip(chain.Skip(1), (a, b) =>
                        new CandidateLink(a.Cell, a.Forced, b.Cell, a.Forced, LinkKind.Weak)),
                    .. chain.Skip(1).Select(node =>
                        new CandidateLink(node.Cell,
                            node.Cell.PencilMarks.GetMarksSet().First(sym => sym != node.Forced),
                            node.Cell, node.Forced, LinkKind.Strong)),
                ],
                Note = $"If {start.Name} is not {symbol.Value}, the chain forces {end.Name} to be. "
                     + $"So {symbol.Value} sits at one end or the other.",
            };

        int mark = updated.Count;

        foreach (var cell in targets)
        {
            cell.PencilMarks.Clear(symbol);
            updated.Add((cell, [symbol]));
        }

        Report(evidence, updated, mark);
        return true;
    }

    /// <summary>
    /// Walks a state back to the start of its chain. Empty when evidence is not being collected,
    /// which is the only case that costs anything.
    /// </summary>
    private static (Cell Cell, Symbol Forced)[] Trace(
        Dictionary<(Cell, Symbol), (Cell, Symbol)>? cameFrom, (Cell, Symbol) node)
    {
        if (cameFrom is null)
            return [];

        var path = new List<(Cell, Symbol)> { node };
        while (cameFrom.TryGetValue(node, out var previous))
        {
            node = previous;
            path.Add(node);
        }

        path.Reverse();
        return [.. path];
    }
}
