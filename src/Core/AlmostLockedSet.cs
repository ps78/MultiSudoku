namespace SudokuLib;

/// <summary>
/// An almost locked set (ALS): n cells of one partition that together hold n+1 candidates.
///
/// Its defining property is that at most one of those n+1 symbols can be missing from the
/// set: take any symbol away and n symbols remain for n cells, which is a locked set and
/// therefore uses all of them. A single bi-value cell is the smallest ALS.
///
/// The class is immutable and only describes the set; the deductions live in the strategies.
/// </summary>
public class AlmostLockedSet
{
    #region Properties

    /// <summary>
    /// The partition the cells were taken from
    /// </summary>
    public Partition Partition { get; }

    /// <summary>
    /// The cells of the set
    /// </summary>
    public IReadOnlyList<Cell> Cells { get; }

    /// <summary>
    /// The n+1 candidates held by the cells
    /// </summary>
    public IReadOnlyList<Symbol> Symbols { get; }

    public int Count => Cells.Count;

    /// <summary>
    /// The candidates as a <see cref="CandidateMask"/>, or every bit set when the board has more
    /// symbols than a mask holds. Either way a test that this mask rules something out is a true
    /// one, which is the only kind a technique may make with it.
    /// </summary>
    internal ulong SymbolMask { get; }

    /// <summary>Whether <see cref="SymbolMask"/> is exact rather than every bit set.</summary>
    private readonly bool _exactMask;

    private readonly Cell[] _cells;

    private readonly Symbol[] _symbols;

    #endregion
    #region Public methods

    private AlmostLockedSet(Partition partition, Cell[] cells, Symbol[] symbols, ulong? mask)
    {
        Partition = partition;
        Cells = _cells = cells;
        Symbols = _symbols = symbols;
        _exactMask = mask.HasValue;
        SymbolMask = mask ?? ~0UL;
    }

    /// <summary>
    /// The cells of the set that still have the given symbol as a candidate
    /// </summary>
    public IEnumerable<Cell> CellsWith(Symbol symbol) => Cells.Where(c => c[symbol]);

    /// <summary>
    /// True if the two sets share a cell, in which case they cannot be combined
    /// </summary>
    public bool Overlaps(AlmostLockedSet other)
    {
        foreach (var cell in _cells)
            if (Array.IndexOf(other._cells, cell) >= 0)
                return true;

        return false;
    }

    /// <summary>
    /// A symbol is a restricted common candidate of two sets if every cell of the one that
    /// holds it sees every cell of the other that holds it. The symbol can then be placed in
    /// at most one of the two sets.
    /// </summary>
    public bool IsRestrictedCommon(AlmostLockedSet other, Symbol symbol)
    {
        bool theirs = false;
        foreach (var cell in other._cells)
            if (cell[symbol])
            {
                theirs = true;
                break;
            }

        if (!theirs)
            return false;

        bool mine = false;
        foreach (var m in _cells)
        {
            if (!m[symbol])
                continue;

            mine = true;
            foreach (var t in other._cells)
                if (t[symbol] && !m.Sees(t))
                    return false;
        }

        return mine;
    }

    /// <summary>
    /// Whether the given symbol is one of the set's candidates.
    /// </summary>
    internal bool Holds(Symbol symbol) => _exactMask
        ? (SymbolMask & CandidateMask.Bit(symbol.Index - 1)) != 0
        : Array.IndexOf(_symbols, symbol) >= 0;

    /// <summary>
    /// How many symbols the two sets hold between them.
    /// </summary>
    internal int CountUnion(AlmostLockedSet other) => _exactMask && other._exactMask
        ? CandidateMask.Count(SymbolMask | other.SymbolMask)
        : Symbols.Union(other.Symbols).Count();

    /// <summary>
    /// Finds every almost locked set of up to <paramref name="maxSize"/> cells in the given
    /// partitions. Passing the partitions of a MultiSudoku finds sets in shared blocks too.
    /// </summary>
    /// <remarks>
    /// Most combinations of cells hold too many candidates to be a set, so where the candidates fit
    /// in a mask each combination is first counted that way, and only the ones holding exactly
    /// n+1 have their symbols listed.
    /// </remarks>
    public static IEnumerable<AlmostLockedSet> Find(IEnumerable<Partition> partitions, int maxSize)
    {
        foreach (var partition in partitions)
        {
            var cells = partition.EmptyCells.ToArray();
            bool masks = CandidateMask.Fits(partition.Symbols.Count);
            ulong[] cellMasks = masks ? [.. cells.Select(c => c.PencilMarks.Mask)] : [];
            int[] indices = [.. Enumerable.Range(0, cells.Length)];

            for (int size = 1; size <= Math.Min(maxSize, cells.Length); size++)
                foreach (var chosen in indices.Combinations(size))
                {
                    ulong union = 0;
                    if (masks)
                    {
                        foreach (int i in chosen)
                            union |= cellMasks[i];

                        if (CandidateMask.Count(union) != size + 1)
                            continue;
                    }

                    var comb = Array.ConvertAll(chosen, i => cells[i]);
                    var symbols = comb.SelectMany(c => c.PencilMarks.GetMarksSet())
                                      .Distinct()
                                      .ToArray();

                    if (symbols.Length == size + 1)
                        yield return new AlmostLockedSet(partition, comb, symbols, masks ? union : null);
                }
        }
    }

    public override string ToString()
        => $"ALS {{{string.Join(',', Cells.Select(c => c.Name))}}} " +
           $"[{string.Join(',', Symbols)}] in {Partition.Name}";

    #endregion
}
