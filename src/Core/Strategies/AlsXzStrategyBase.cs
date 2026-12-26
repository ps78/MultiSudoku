namespace SudokuLib.Strategies;

/// <summary>
/// The ALS-XZ rule, shared by every technique built on two almost locked sets.
///
/// Take two non-overlapping almost locked sets A and B with at least two common candidates.
/// If x is a restricted common candidate it can go into at most one of them, so at least one
/// of the two sets is missing x - and a set missing one of its symbols is locked on the rest.
/// Every other common candidate z is therefore placed inside A or inside B, and no cell
/// seeing all the z candidates of both sets can hold z.
///
/// This one rule covers the whole wing family; the derived strategies differ only in the
/// size of the sets they accept, which is what makes one of them harder than the next.
///
/// Partition-scoped: the sets are taken from every partition, so they may lie in the shared
/// blocks of a MultiSudoku.
///
/// https://www.sudokuwiki.org/Almost_Locked_Sets
/// </summary>
public abstract class AlsXzStrategyBase(string name, SolverStrategyLevel level, int priority,
                                        int maxAlsSize) :
    StrategyBase(name, StrategyType.PencilMark, level, priority, true, false)
{
    /// <summary>
    /// Largest almost locked set the search builds
    /// </summary>
    public int MaxAlsSize { get; init; } = maxAlsSize;

    /// <summary>
    /// Decides which pairs of sets belong to this technique. Called only for pairs that
    /// already satisfy the ALS-XZ preconditions.
    /// </summary>
    protected abstract bool Accept(AlmostLockedSet first, AlmostLockedSet second);

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        var sets = AlmostLockedSet.Find(sudoku.Partitions, MaxAlsSize).ToArray();
        if (sets.Length < 2)
            return;

        var holders = new Holders(sudoku, sets);

        // Every pair of sets is a candidate, so this loop is run tens of thousands of times on one
        // position, and nearly every pair fails. The tests are ordered cheapest first, and all of
        // them are pure, so the order cannot change what is found: measured over a hundred hard
        // 9x9s, about half the pairs share two candidates, and of those fewer than one in twenty
        // has a restricted one.
        for (int i = 0; i < sets.Length; i++)
            for (int j = i + 1; j < sets.Length; j++)
            {
                var (first, second) = (sets[i], sets[j]);

                // two common candidates at the least; see CandidateMask for why this may say no
                if (CandidateMask.Count(first.SymbolMask & second.SymbolMask) < 2 ||
                    first.Overlaps(second) || !Accept(first, second) ||
                    !holders.AnyRestrictedCommon(i, j))
                    continue;

                // in the first set's order, which decides which restricted candidate is tried first
                var common = first.Symbols.Where(second.Holds).ToArray();
                if (common.Length < 2)
                    continue;

                // Eliminate finds no target for nearly every symbol it is offered, so it is only
                // offered the ones the bit sets say it will find one for
                foreach (var restricted in common.Where(s => first.IsRestrictedCommon(second, s)))
                    foreach (var target in common.Where(s => s != restricted))
                        if (holders.AnyTarget(i, j, target) &&
                            Eliminate(first, second, target, restricted, ref updated))
                            return;
            }
    }

    /// <param name="restricted">The restricted common candidate that locks one of the two sets.
    /// Not needed to eliminate, but it is the linchpin of the argument and so has to be here for
    /// the technique to be able to explain itself.</param>
    private bool Eliminate(AlmostLockedSet first, AlmostLockedSet second, Symbol symbol,
                           Symbol restricted, ref List<CellSymbolGroup> updated)
    {
        var holders = first.CellsWith(symbol).Concat(second.CellsWith(symbol)).ToArray();
        var targets = holders.CommonPeers(symbol);

        int mark = updated.Count;

        foreach (var cell in targets)
        {
            cell.PencilMarks.Clear(symbol);
            updated.Add((cell, [symbol]));
        }

        if (targets.Length == 0)
            return false;

        Report(new PatternInstance(this)
        {
            Cells =
            [
                .. first.Cells.Select(c => new CellNote(c, EvidenceRole.SetA)),
                .. second.Cells.Select(c => new CellNote(c, EvidenceRole.SetB)),
            ],
            Candidates =
            [
                .. first.Cells.SelectMany(c => c.PencilMarks.GetMarksSet()
                    .Where(s => s != restricted && s != symbol)
                    .Select(s => new CandidateNote(c, s, EvidenceRole.SetA))),
                .. second.Cells.SelectMany(c => c.PencilMarks.GetMarksSet()
                    .Where(s => s != restricted && s != symbol)
                    .Select(s => new CandidateNote(c, s, EvidenceRole.SetB))),
                .. first.CellsWith(restricted).Concat(second.CellsWith(restricted)).Select(c =>
                    new CandidateNote(c, restricted, EvidenceRole.Pattern,
                        "restricted: it fits in at most one set")),
                .. holders.Select(c => new CandidateNote(c, symbol, EvidenceRole.Pincer)),
            ],
            Partitions =
            [
                new(first.Partition, EvidenceRole.SetA, "holds the first set"),
                new(second.Partition, EvidenceRole.SetB, "holds the second set"),
            ],
            Eliminations = [.. updated.Skip(mark)],
            Note = $"{restricted.Value} fits in at most one of the two sets, so the other is locked - "
                 + $"which puts {symbol.Value} inside one set or the other.",
        });

        return true;
    }

    /// <summary>
    /// For every set and each of its symbols: the cells that hold the symbol, and the cells that see
    /// every one of those — both as bit sets over cell ids. With them, whether two sets have a
    /// restricted common candidate at all is a few word operations per symbol rather than a
    /// visibility test per pair of cells.
    /// <para>
    /// Read off the board once per pass, which is sound because the pair loop changes nothing
    /// until it eliminates, and returns as soon as it has. Only ever used to rule a pair out:
    /// a pair that passes goes on to <see cref="AlmostLockedSet.IsRestrictedCommon"/> as before.
    /// </para>
    /// </summary>
    private sealed class Holders
    {
        private readonly AlmostLockedSet[] _sets;

        /// <summary>Words per bit set.</summary>
        private readonly int _words;

        /// <summary>Slots per set: one per symbol it can hold, in the order of its Symbols.</summary>
        private readonly int _slots;

        private readonly ulong[] _held;

        private readonly ulong[] _seenByAll;

        /// <summary>Per symbol index: the empty cells that still have it as a candidate.</summary>
        private readonly ulong[] _candidates;

        public Holders(MultiSudoku sudoku, AlmostLockedSet[] sets)
        {
            _sets = sets;
            _words = (sudoku.Cells.Max(c => c.Id) + 64) / 64;
            _slots = sets.Max(s => s.Symbols.Count);
            _held = new ulong[sets.Length * _slots * _words];
            _seenByAll = new ulong[sets.Length * _slots * _words];
            _candidates = new ulong[(sudoku.Symbols.Count + 1) * _words];

            foreach (var cell in sudoku.Cells)
            {
                if (!cell.Empty)
                    continue;

                var marks = cell.PencilMarks.Marks;
                for (int i = 1; i < marks.Length; i++)
                    if (marks[i])
                        _candidates[i * _words + (cell.Id >> 6)] |= 1UL << cell.Id;
            }

            // a cell's peers: every other cell it shares a partition with
            var peers = new Dictionary<Cell, ulong[]>();
            ulong[] PeersOf(Cell cell)
            {
                if (peers.TryGetValue(cell, out var known))
                    return known;

                var bits = new ulong[_words];
                foreach (var partition in cell.Partitions)
                    foreach (var peer in partition)
                        if (peer != cell)
                            bits[peer.Id >> 6] |= 1UL << peer.Id;
                return peers[cell] = bits;
            }

            for (int set = 0; set < sets.Length; set++)
                for (int slot = 0; slot < sets[set].Symbols.Count; slot++)
                {
                    var symbol = sets[set].Symbols[slot];
                    var held = _held.AsSpan(Offset(set, slot), _words);
                    var seen = _seenByAll.AsSpan(Offset(set, slot), _words);
                    seen.Fill(~0UL);

                    foreach (var cell in sets[set].Cells)
                        if (cell[symbol])
                        {
                            held[cell.Id >> 6] |= 1UL << cell.Id;

                            var cellPeers = PeersOf(cell);
                            for (int w = 0; w < _words; w++)
                                seen[w] &= cellPeers[w];
                        }
                }
        }

        /// <summary>
        /// Whether some symbol both sets hold is held, in the second set, only by cells that see
        /// every cell holding it in the first — which is what makes it a restricted common
        /// candidate.
        /// </summary>
        public bool AnyRestrictedCommon(int first, int second)
        {
            var mine = _sets[first].Symbols;
            var theirs = _sets[second].Symbols;

            for (int slot = 0; slot < mine.Count; slot++)
                for (int other = 0; other < theirs.Count; other++)
                    if (mine[slot] == theirs[other] && Covers(first, slot, second, other))
                        return true;

            return false;
        }

        /// <summary>
        /// Whether some empty cell still has <paramref name="symbol"/> as a candidate and sees
        /// every cell of both sets that holds it — the cells <see cref="Eliminate"/> takes it from.
        /// </summary>
        public bool AnyTarget(int first, int second, Symbol symbol)
        {
            int mine = Slot(first, symbol), theirs = Slot(second, symbol);
            if (mine < 0 || theirs < 0)
                return true;

            var seenByFirst = _seenByAll.AsSpan(Offset(first, mine), _words);
            var seenBySecond = _seenByAll.AsSpan(Offset(second, theirs), _words);
            var candidates = _candidates.AsSpan(symbol.Index * _words, _words);

            for (int w = 0; w < _words; w++)
                if ((seenByFirst[w] & seenBySecond[w] & candidates[w]) != 0)
                    return true;

            return false;
        }

        /// <summary>Where the symbol is among the set's symbols, or -1.</summary>
        private int Slot(int set, Symbol symbol)
        {
            var symbols = _sets[set].Symbols;
            for (int slot = 0; slot < symbols.Count; slot++)
                if (symbols[slot] == symbol)
                    return slot;
            return -1;
        }

        private bool Covers(int first, int slot, int second, int other)
        {
            var seen = _seenByAll.AsSpan(Offset(first, slot), _words);
            var held = _held.AsSpan(Offset(second, other), _words);

            for (int w = 0; w < _words; w++)
                if ((held[w] & ~seen[w]) != 0)
                    return false;

            return true;
        }

        private int Offset(int set, int slot) => (set * _slots + slot) * _words;
    }
}
