namespace SudokuLib.Strategies;

/// <summary>
/// A fish that almost works. In n base lines the candidates for one symbol lie in n cover
/// lines except for a few extra cells - the fins - which all sit in one block. Either no fin
/// holds the symbol, in which case the plain fish applies and the cover lines are emptied
/// outside the base lines, or a fin holds it and the symbol leaves the rest of the fin block.
/// A candidate that is in a cover line, in the fin block and outside the base lines is
/// therefore eliminated either way.
///
/// The sashimi variant, where one corner of the fish is missing, needs no extra handling: it
/// is the same argument with fewer candidates in the base lines.
///
/// Base for <see cref="Advanced.FinnedXWingStrategy"/> (n=2) and
/// <see cref="Advanced.FinnedSwordFishStrategy"/> (n=3).
///
/// Geometry-scoped, like the plain <see cref="NFishStrategy"/>: base and cover lines are the
/// rows and columns of a single grid.
///
/// https://www.sudokuwiki.org/Finned_X_Wing
/// </summary>
public abstract class FinnedFishStrategy(int n, string name, SolverStrategyLevel level, int priority) :
    StrategyBase(name, StrategyType.PencilMark, level, priority, true, false)
{
    public int N { get; init; } = n;

    /// <summary>
    /// Largest number of cover lines the fins may add to the fish
    /// </summary>
    public int MaxFinLines { get; set; } = 3;

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
            foreach (var baseType in new[] { PartitionType.Row, PartitionType.Column })
            {
                var coverType = baseType.Perpendicular();
                var covers = subSudoku.GetPartitions(coverType).ToArray();
                bool masks = CandidateMask.Fits(covers.Length);

                // for every symbol the base lines it is still a candidate in, and which cover lines
                // its candidates there sit on
                var bySymbol = new Dictionary<Symbol, List<(Partition Line, Cell[] Cells, ulong Covers)>>();
                foreach (var line in subSudoku.GetPartitions(baseType))
                    foreach (var group in line.GetCellsBySymbol(minCellCount: 2))
                    {
                        if (!bySymbol.TryGetValue(group.Symbol, out var lines))
                            bySymbol[group.Symbol] = lines = [];

                        ulong onCovers = 0;
                        if (masks)
                            foreach (var cell in group.Cells)
                                onCovers |= CandidateMask.Bit(
                                    Array.IndexOf(covers, cell.Partition(coverType, subSudoku)));

                        lines.Add((line, [.. group.Cells], onCovers));
                    }

                foreach (var (symbol, lines) in bySymbol.Where(kv => kv.Value.Count >= N))
                    foreach (var baseComb in lines.Combinations(N))
                    {
                        // Most combinations spread over far too many cover lines to be a fish at
                        // all. Eliminate's first test, made here on the masks before it builds
                        // anything to make it with.
                        if (masks && !FinCount(baseComb))
                            continue;

                        if (Eliminate(subSudoku, symbol, baseComb, coverType, ref updated))
                            return;
                    }
            }
    }

    /// <summary>
    /// Whether the base lines' candidates lie on more cover lines than a plain fish and no more
    /// than the fins may add, counted on the masks.
    /// </summary>
    private bool FinCount((Partition Line, Cell[] Cells, ulong Covers)[] baseComb)
    {
        ulong union = 0;
        foreach (var b in baseComb)
            union |= b.Covers;

        int coverLines = CandidateMask.Count(union);
        return coverLines > N && coverLines <= N + MaxFinLines;
    }

    /// <summary>
    /// Whether there is at least one fin and every fin is in the same block, given which cover line
    /// and which block each candidate is in.
    /// </summary>
    private static bool FinsShareABlock(Partition[] coverComb, Partition[] onCover, Partition[] inBlock)
    {
        Partition? finBlock = null;

        for (int k = 0; k < onCover.Length; k++)
        {
            if (Array.IndexOf(coverComb, onCover[k]) >= 0)
                continue;

            if (finBlock is null)
                finBlock = inBlock[k];
            else if (finBlock != inBlock[k])
                return false;
        }

        return finBlock is not null;
    }

    private bool Eliminate(Sudoku subSudoku, Symbol symbol, (Partition Line, Cell[] Cells, ulong Covers)[] baseComb,
                           PartitionType coverType, ref List<CellSymbolGroup> updated)
    {
        var candidates = baseComb.SelectMany(b => b.Cells).ToArray();
        var onCover = Array.ConvertAll(candidates, c => c.Partition(coverType, subSudoku));
        var coverLines = onCover.Distinct().ToArray();

        // without extra cover lines this is a plain fish, which NFishStrategy already covers
        if (coverLines.Length <= N || coverLines.Length > N + MaxFinLines)
            return false;

        var inBlock = Array.ConvertAll(candidates, c => c.Block(subSudoku));
        HashSet<Cell>? baseCells = null;

        foreach (var coverComb in coverLines.Combinations(N))
        {
            // The test below, made on what was worked out above: a candidate is a fin when the
            // cover line it is on was not chosen. Nearly every choice of cover lines fails it, and
            // it is the one place this technique spends its time.
            if (!FinsShareABlock(coverComb, onCover, inBlock))
                continue;

            var fins = candidates.Where(c => !coverComb.Any(cl => cl.Contains(c))).ToArray();

            // the whole fish only holds if all fins share one block
            var blocks = fins.Select(c => c.Block(subSudoku)).Distinct().ToArray();
            if (blocks.Length != 1)
                continue;

            baseCells ??= baseComb.SelectMany(b => b.Line).ToHashSet();

            var targets = coverComb
                .SelectMany(cl => cl)
                .Where(c => c[symbol] && !baseCells.Contains(c) && blocks[0].Contains(c))
                .ToArray();

            int mark = updated.Count;

            foreach (var cell in targets)
            {
                cell.PencilMarks.Clear(symbol);
                updated.Add((cell, [symbol]));
            }

            if (targets.Length > 0)
            {
                var body = candidates.Except(fins).ToArray();

                Report(new PatternInstance(this)
                {
                    Cells =
                    [
                        .. body.Select(c => new CellNote(c, EvidenceRole.Pattern)),
                        .. fins.Select(c => new CellNote(c, EvidenceRole.Fin)),
                    ],
                    Candidates =
                    [
                        .. body.Select(c => new CandidateNote(c, symbol, EvidenceRole.Pattern)),
                        .. fins.Select(c => new CandidateNote(c, symbol, EvidenceRole.Fin,
                               "spoils the fish")),
                    ],
                    Partitions =
                    [
                        .. baseComb.Select(b => new PartitionNote(b.Line, EvidenceRole.SetA, "base line")),
                        .. coverComb.Select(cl => new PartitionNote(cl, EvidenceRole.SetB, "cover line")),
                        new(blocks[0], EvidenceRole.Witness, "holds every fin"),
                    ],
                    Eliminations = [.. updated.Skip(mark)],
                    Note = $"Either no fin holds {symbol.Value} and the fish is real, or one does "
                         + $"and {symbol.Value} leaves the rest of {blocks[0].Name}. These cells "
                         + $"lose it either way.",
                });
                return true;
            }
        }

        return false;
    }
}
