namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Simple colouring (single-digit colouring). For one symbol the conjugate pairs - the
/// partitions where it is a candidate in exactly two cells - form a graph. Colouring a
/// connected component alternately gives two sets of which exactly one is entirely true:
///
///   - colour wrap: if two cells of the same colour see each other, that colour cannot be
///     the true one and the symbol is removed from all of its cells;
///   - colour trap: a cell outside the component that sees both colours cannot hold the
///     symbol, because one of the two colours is true.
///
/// Partition-scoped: the conjugate pairs are taken from every partition, so a component may
/// span the overlapping grids of a MultiSudoku.
///
/// https://www.sudokuwiki.org/Singles_Chains
/// </summary>
public class SimpleColouringStrategy() :
    StrategyBase("Simple colouring", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 153,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        var bySymbol = sudoku.Partitions
            .SelectMany(p => p.GetStrongPairs())
            .Distinct()
            .GroupBy(sp => sp.Symbol);

        foreach (var group in bySymbol)
        {
            var links = new Dictionary<Cell, List<Cell>>();
            foreach (var pair in group)
            {
                if (!links.TryGetValue(pair.Cell1, out var l1))
                    links[pair.Cell1] = l1 = [];
                if (!links.TryGetValue(pair.Cell2, out var l2))
                    links[pair.Cell2] = l2 = [];
                l1.Add(pair.Cell2);
                l2.Add(pair.Cell1);
            }

            var visited = new HashSet<Cell>();
            foreach (var start in links.Keys)
            {
                if (!visited.Add(start))
                    continue;

                // an odd cycle means the puzzle is already broken - leave it to the solver
                if (!TryColour(start, links, visited, out var colours))
                    continue;

                if (Wrap(group.Key, colours, links, ref updated) ||
                    Trap(group.Key, colours, links, ref updated))
                    return;
            }
        }
    }

    /// <summary>
    /// Two-colours the connected component of <paramref name="start"/> and adds every cell of
    /// it to <paramref name="visited"/>. Returns false if the component is not bipartite.
    /// </summary>
    private static bool TryColour(Cell start, Dictionary<Cell, List<Cell>> links,
                                  HashSet<Cell> visited, out Dictionary<Cell, bool> colours)
    {
        colours = new Dictionary<Cell, bool> { { start, false } };
        var queue = new Queue<Cell>([start]);
        bool bipartite = true;

        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            foreach (var neighbour in links[cell])
            {
                visited.Add(neighbour);
                if (colours.TryGetValue(neighbour, out bool existing))
                    bipartite &= existing != colours[cell];
                else
                {
                    colours[neighbour] = !colours[cell];
                    queue.Enqueue(neighbour);
                }
            }
        }

        return bipartite;
    }

    /// <summary>
    /// Colour wrap: two cells of one colour seeing each other rule that colour out entirely.
    /// </summary>
    private bool Wrap(Symbol symbol, Dictionary<Cell, bool> colours,
                      Dictionary<Cell, List<Cell>> links, ref List<CellSymbolGroup> updated)
    {
        foreach (bool colour in new[] { false, true })
        {
            var cells = colours.Where(c => c.Value == colour).Select(c => c.Key).ToArray();

            // the offending pair is the witness for the whole deduction, so it is kept rather
            // than thrown away by an Any()
            var clash = cells.Combinations(2).FirstOrDefault(comb => comb[0].Sees(comb[1]));
            if (clash is null)
                continue;

            // the cells being cleared are themselves the premise, so record before mutating
            PatternInstance? evidence = null;
            if (Evidence is not null)
                evidence = new PatternInstance(this)
                {
                    Cells = [.. Colouring(colours)],
                    Candidates = [.. ColouredCandidates(colours, symbol)],
                    Links = [.. Graph(links, symbol),
                             new(clash[0], clash[1], symbol, LinkKind.Weak)],
                    Note = $"{clash[0].Name} and {clash[1].Name} share the same colour and see each "
                         + $"other, so that colour cannot be the true one.",
                };

            int mark = updated.Count;

            foreach (var cell in cells)
            {
                cell.PencilMarks.Clear(symbol);
                updated.Add((cell, [symbol]));
            }

            Report(evidence, updated, mark);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Colour trap: a cell outside the component seeing both colours cannot hold the symbol.
    /// </summary>
    private bool Trap(Symbol symbol, Dictionary<Cell, bool> colours,
                      Dictionary<Cell, List<Cell>> links, ref List<CellSymbolGroup> updated)
    {
        var onCells = colours.Where(c => c.Value).Select(c => c.Key).ToArray();
        var offCells = colours.Where(c => !c.Value).Select(c => c.Key).ToArray();

        var targets = onCells
            .SelectMany(c => c.Partitions)
            .SelectMany(p => p.EmptyCells)
            .Distinct()
            .Where(c => !colours.ContainsKey(c) && c[symbol] &&
                        onCells.Any(o => o.Sees(c)) && offCells.Any(o => o.Sees(c)))
            .ToArray();

        int mark = updated.Count;

        foreach (var cell in targets)
        {
            cell.PencilMarks.Clear(symbol);
            updated.Add((cell, [symbol]));
        }

        if (targets.Length == 0)
            return false;

        if (Evidence is not null)
            Report(new PatternInstance(this)
            {
                Cells = [.. Colouring(colours)],
                Candidates =
                [
                    .. ColouredCandidates(colours, symbol),
                    // which cell of each colour catches the target is the argument, not decoration
                    .. targets.SelectMany(t => new[]
                    {
                        new CandidateNote(onCells.First(o => o.Sees(t)), symbol, EvidenceRole.Pincer),
                        new CandidateNote(offCells.First(o => o.Sees(t)), symbol, EvidenceRole.Pincer),
                    }),
                ],
                Links = [.. Graph(links, symbol)],
                Eliminations = [.. updated.Skip(mark)],
                Note = $"One of the two colours is entirely {symbol.Value}, and these cells see both "
                     + $"colours, so they cannot be.",
            });

        return true;
    }

    /// <summary>The component's cells, split into the two colour classes.</summary>
    private static IEnumerable<CellNote> Colouring(Dictionary<Cell, bool> colours)
        => colours.Select(c => new CellNote(c.Key,
               c.Value ? EvidenceRole.SetA : EvidenceRole.SetB,
               c.Value ? "colour A" : "colour B"));

    /// <inheritdoc cref="Colouring"/>
    private static IEnumerable<CandidateNote> ColouredCandidates(Dictionary<Cell, bool> colours, Symbol symbol)
        => colours.Select(c => new CandidateNote(c.Key, symbol,
               c.Value ? EvidenceRole.SetA : EvidenceRole.SetB));

    /// <summary>
    /// The conjugate-pair graph as links, each edge once. This is the picture the technique is
    /// usually drawn as, and it was previously not available outside the search.
    /// </summary>
    private static IEnumerable<CandidateLink> Graph(Dictionary<Cell, List<Cell>> links, Symbol symbol)
        => links.SelectMany(kv => kv.Value
                    .Where(other => kv.Key.Id < other.Id)
                    .Select(other => new CandidateLink(kv.Key, other, symbol, LinkKind.Strong)));
}
