namespace SudokuLib;

/// <param name="seed">
/// Fixes the random source, so that the same solver makes the same puzzles every time. Left open
/// in the application, where a repeated puzzle is the one thing a generator must not do; supplied
/// by the tests, which otherwise assert about a different puzzle on every run and can only say
/// something vague about all of them.
/// </param>
public class SimpleMultiSolver(MultiSudokuProxy proxy, int? seed = null) : IMultiSolver
{
    #region Fields

    /// <summary>
    /// Number of iterations / recursions that the last Solve() used
    /// </summary>
    private ulong _iterationCount = 0;

    /// <summary>
    /// The proxy object used to create the solver
    /// </summary>
    private readonly MultiSudokuProxy _proxy = proxy;

    /// <summary>
    /// State-independent features of the Sudoku, initialized in the constructor
    /// </summary>
    private readonly Structure _structure = new(proxy);

    /// <summary>
    /// Random number generator used for all non-deterministic processes.
    /// Pass a seed to the constructor to make everything deterministic.
    /// </summary>
    private readonly Random _rand = seed is int value ? new Random(value) : new Random();

    #endregion
    #region Subclasses

    /// <summary>
    /// Stores structural information about the Multi-Sudoku, which does not
    /// change as the state changes
    /// 
    /// NOTE: cell.Id == cell index in array (0-based)
    /// </summary>
    public class Structure
    {
        /// <summary>
        /// Number of rows, columns, blocks and symbols
        /// </summary>
        public readonly int Size;

        /// <summary>
        /// Number of cells in the Sudoku, equals Size^2
        /// </summary>
        public readonly int CellCount;

        /// <summary>
        /// Number of partitions in the Sudoku
        /// </summary>
        public readonly int PartitionCount;

        /// <summary>
        /// Index of each partition of a specific cell (1st index). 
        /// The second index runs from 0 to the number of partitions for that cell minus 1
        /// </summary>
        public readonly int[][] PartByCell;

        /// <summary>
        /// Indices of all cells (2nd index) of a given partition index (1st index)
        /// </summary>
        public readonly int[,] CellsByPart;

        /// <summary>
        /// Bit pattern with a 1 for each symbol set
        /// </summary>
        public readonly ulong AllMarkBitPattern;

        /// <summary>
        /// Bit patterns for each symbol (0-based) consisting of just that bit set
        /// </summary>
        public readonly ulong[] MarkBitPattern;

        /// <summary>
        /// Bit patterns for each symbol (0-based) consisting of just that bit cleared
        /// </summary>
        public readonly ulong[] NotMarkBitPattern;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="size">Number of symbols or cells in a partition</param>
        public Structure(MultiSudokuProxy proxy)
        {
            Size = proxy.Size;

            // To assign a 0-based index to cells and partitions, we need to order them by name
            var partitionIds = proxy.AllPartitions.GenerateIds();
            Dictionary<string, (int idx, PartitionProxy part)> partitions =
                partitionIds.Select(kv => (kv.Key.Name, (kv.Value, kv.Key))).ToDictionary();

            var cellIds = proxy.AllCells.GenerateIds();
            Dictionary<string, (int idx, CellProxy cell)> cells =
                cellIds.Select(kv => (kv.Key.Name, (kv.Value, kv.Key))).ToDictionary();

            CellCount = cellIds.Count;
            PartitionCount = partitionIds.Count;

            // temporary structure needed to create the final PartByCell array
            Dictionary<int, List<int>> tmpPartByCell = cells.Values
                .OrderBy(kv => kv.idx)
                .Select(kv => (kv.idx, new List<int>()))
                .ToDictionary();

            CellsByPart = new int[partitions.Count, Size];

            foreach (var (partName, (partId, part)) in partitions)
            {
                int i = 0;
                foreach (var cell in part.Cells)
                {
                    int cellId = cells[cell.Name].idx;
                    CellsByPart[partId, i++] = cellId;
                    tmpPartByCell[cellId].Add(partId);
                }
            }
            PartByCell = new int[tmpPartByCell.Count][];
            foreach (var kv in tmpPartByCell)
                PartByCell[kv.Key] = [.. kv.Value];

            AllMarkBitPattern = 0;
            MarkBitPattern = new ulong[Size];
            NotMarkBitPattern = new ulong[Size];
            for (int i = 0; i < Size; i++)
            {
                AllMarkBitPattern |= (1UL << i);
                MarkBitPattern[i] = 1UL << i;
            }
            for (int i = 0; i < Size; i++)
            {
                NotMarkBitPattern[i] = AllMarkBitPattern ^ MarkBitPattern[i];
            }
        }

        /// <summary>
        /// Returns a linear left-to-right, top-down index of the given row/col coordinate
        /// </summary>
        public int Linear(RowCol rc) => rc.Row * Size + rc.Col;
    }

    /// <summary>
    /// State supports max 64 symbols.
    /// </summary>
    public class State
    {
        public readonly Structure Structure;

        /// <summary>
        /// Linear array storing the cell values. Index corresponds to the 
        /// cell-id
        /// 0 for empty
        /// </summary>
        private readonly byte[] _cells = [];

        /// <summary>
        /// bits representing the pencil marks for each cell
        /// </summary>
        private readonly ulong[] _marks = [];

        /// <summary>
        /// Contains the number of marks for each symbol for each partition
        /// values are stored like this: 
        /// 1st index = partition id, 
        /// 2nd index = symbol-id minus 0 (i.e. zero-based)
        /// </summary>
        private readonly byte[,] _markCount;

        public State(Structure structure)
        {
            Structure = structure;

            _cells = new byte[structure.CellCount];
            _marks = new ulong[structure.CellCount];
            _markCount = new byte[structure.CellsByPart.GetLength(0), structure.Size];

            ResetMarks();
        }

        public State(State other) : this(other.Structure)
        {
            Array.Copy(other._cells, _cells, _cells.Length);
            Array.Copy(other._marks, _marks, _marks.Length);
            Array.Copy(other._markCount, _markCount, _markCount.Length);
        }

        /// <summary>
        /// If any cell that had a value as been cleared, ResetMarks() must be 
        /// called to reset the marks for all cells such that a consistent state 
        /// is established. Also called by the constructor
        /// </summary>
        public void ResetMarks()
        {
            Array.Fill(_marks, Structure.AllMarkBitPattern);
            for (int i = 0; i < _markCount.GetLength(0); i++)
                for (int j = 0; j < _markCount.GetLength(1); j++)
                    _markCount[i, j] = (byte)Structure.Size;
        }

        /// <summary>
        /// Removes all marks that can be removed given the current cell values
        /// This does not need to be called, unless a cell has been cleared 
        /// when it had a value before. ResetMarks() should be called before.
        /// </summary>
        public void ReduceMarks()
        {
            // we simply set each non-empty cell to its value, this will clear all marks 
            // that can be cleared
            for (int i = 0; i < _cells.Length; i++)
                if (_cells[i] != 0)
                    SetValue(i, _cells[i]);
        }

        /// <summary>
        /// Checks if the state is still solvable
        /// </summary>
        public bool IsValid()
        {
            // checks the partition with the given id:
            //   - if a cell has a value, check that no other cell in that partition has the same value
            //   - all symbols must be present either as cell value or as mark 
            bool check(int partId)
            {
                ulong sum = 0;
                for (int i = 0; i < Structure.Size; i++)
                {
                    int cellIdx = Structure.CellsByPart[partId, i];
                    ulong combinedValue = ((_cells[cellIdx] == 0) ? _marks[cellIdx] : Structure.MarkBitPattern[_cells[cellIdx] - 1]);
                    // for a cell with a value, check that no other cell in that partition has the same value or a candidate set
                    if (_cells[cellIdx] != 0)
                        if ((Structure.MarkBitPattern[_cells[cellIdx] - 1] & sum) != 0)
                            return false;
                    sum |= combinedValue;
                }
                return sum == Structure.AllMarkBitPattern;
            }

            // all non-empty cells have at least one candidate
            for (int i = 0; i < _cells.Length; i++)
                if (_cells[i] == 0 && _marks[i] == 0)
                    return false;

            // all partitions have all values as cell values or candidates exactly once
            for (int partIdx = 0; partIdx < Structure.PartitionCount; partIdx++)
                if (!check(partIdx))
                    return false;

            return true;
        }

        /// <summary>
        /// Sets the value of the cell with the given index.
        /// If value is not 0, this will also clear all marks in the
        /// 3 partitions of the cell for this value
        /// </summary>
        /// <param name="cellIdx"></param>
        /// <param name="value"></param>
        public void SetValue(int cellIdx, byte value)
        {
            _cells[cellIdx] = value;
            if (value != 0)
            {
                // reduce the mark count in each partition for each mark set
                // in the given cell by 1
                foreach (byte symbol in GetMarksSet(cellIdx))
                    for (int i = 0; i < Structure.PartByCell[cellIdx].Length; i++)
                        _markCount[Structure.PartByCell[cellIdx][i], symbol - 1]--;

                for (int i = 0; i < Structure.PartByCell[cellIdx].Length; i++)
                {
                    int partIdx = Structure.PartByCell[cellIdx][i];
                    for (int j = 0; j < Structure.Size; j++)
                    {
                        int cellId = Structure.CellsByPart[partIdx, j];
                        if (cellId != cellIdx && GetValue(cellId) == 0)
                            ClearMark(cellId, value);
                    }
                }

                // clear all marks for the given cell
                _marks[cellIdx] = 0;
            }
            // if the value is 0, we need to also need to reset the marks
            else if (value == 0)
            {
                ResetMarks();
                ReduceMarks();
            }
        }

        /// <summary>
        /// Returns the value at the given cell
        /// </summary>
        public byte GetValue(int cellIdx) => _cells[cellIdx];

        /// <summary>
        /// Returns the number of empty cells
        /// </summary>
        public int CountEmptyCells() => _cells.Count(c => c == 0);

        /// <summary>
        /// Returns the number of non-empty cells
        /// </summary>
        /// <returns></returns>
        public int CountNonEmptyCells() => _cells.Length - CountEmptyCells();

        /// <summary>
        /// Returns the linear indices of all non-empty cells
        /// </summary>
        public int[] GetNonEmptyCells()
        {
            List<int> result = [];
            for (int i = 0; i < _cells.Length; i++)
                if (_cells[i] != 0)
                    result.Add(i);
            return [.. result];
        }

        /// <summary>
        /// Returns the mark for the cell with the given index and the symbol.
        /// True means the symbol is still a candidate, False means the symbol cannot be in that cell
        /// </summary>
        public bool GetMark(int cellIdx, byte symbol) => (_marks[cellIdx] & Structure.MarkBitPattern[symbol - 1]) != 0;

        /// <summary>
        /// Clears the marks at (row,col) for the given symbol (i.e. sets the bit to false)
        /// </summary>
        public void ClearMark(int cellIdx, byte symbol)
        {
            if (GetMark(cellIdx, symbol))
            {
                _marks[cellIdx] &= Structure.NotMarkBitPattern[symbol - 1];
                for (int i = 0; i < Structure.PartByCell[cellIdx].Length; i++)
                    _markCount[Structure.PartByCell[cellIdx][i], symbol - 1]--;
            }
        }

        /// <summary>
        /// Number of marks set for the given cell (i.e. set to true)
        /// </summary>
        public int CountMarksSet(int cellIdx) => MarkCount(cellIdx);

        /// <summary>
        /// How many candidates the given cell still has, without building the list of them.
        /// <para>
        /// The same answer as <see cref="CountMarksSet"/> in one instruction rather than one loop
        /// over the symbols. The marks are already a bit set, so the count is a population count;
        /// what made this worth adding is that the singles sweep asks it for every open cell on
        /// every pass, and the generator asks the sweep for every clue it tries to remove.
        /// </para>
        /// </summary>
        public int MarkCount(int cellIdx) => System.Numerics.BitOperations.PopCount(_marks[cellIdx]);

        /// <summary>
        /// The one candidate of a cell that has exactly one — the naked single's value.
        /// <para>
        /// Only meaningful when <see cref="MarkCount"/> is 1, which is the only place it is asked.
        /// Reading the lowest set bit avoids the array <see cref="GetMarksSet"/> would allocate to
        /// hand back a single byte.
        /// </para>
        /// </summary>
        public byte SingleMark(int cellIdx) => (byte)(System.Numerics.BitOperations.TrailingZeroCount(_marks[cellIdx]) + 1);

        /// <summary>
        /// Returns all symbols for which the mark is set in the given cell
        /// </summary>
        public byte[] GetMarksSet(int cellIdx)
        {
            var lst = new List<byte>();
            for (byte i = 0; i < Structure.Size; i++)
                if (((_marks[cellIdx] >> i) & 1UL) == 1UL)
                    lst.Add((byte)(i + 1));
            return [.. lst];
        }

        /// <summary>
        /// Returns the symbols for the given partition that only appear once in that partition
        /// </summary>
        public List<(byte symbol, int cellIdx)> GetHiddenSingles(int partIdx)
        {
            var result = new List<(byte, int)>();
            for (int i = 0; i < Structure.Size; i++)
                if (_markCount[partIdx, i] == 1)
                {
                    byte symbol = (byte)(i + 1);
                    for (int pos = 0; pos < Structure.Size; pos++)
                    {
                        int cellIdx = Structure.CellsByPart[partIdx, pos];
                        if (GetMark(cellIdx, symbol))
                        {
                            result.Add((symbol, cellIdx));
                            break;
                        }
                    }
                }

            return result;
        }

        /// <summary>
        /// Returns true if all cells have a value (does not check that this is
        /// a valid Sudoku)
        /// </summary>
        public bool IsSolved() => !_cells.Any(c => c == 0);
    }

    #endregion
    #region Public Properties and Methods

    /// <summary>
    /// Number of iterations / recursions that the last Solve() used
    /// </summary>
    public ulong IterationCount { get => _iterationCount; }

    /// <summary>
    /// Solves the given Sudoku (in-place)
    /// Aborts if there are 0 solutions or if the number of maxSolutions is reached
    /// </summary>
    /// <param name="sudoku"></param>
    /// <param name="maxSolutions"></param>
    /// <returns>The number of solutions of the given Sudoku. Cannot be more than maxSolutions</returns>
    /// <exception cref="ArgumentException"></exception>
    public int Solve(MultiSudoku sudoku, int maxSolutions = 2)
    {
        if (!sudoku.Proxy.Equals(_proxy))
            throw new ArgumentException("This solver is not configured for the structure of the given MultiSudoku");

        var state = StateFromSudoku(sudoku);

        int solutionCount = Solve(ref state, maxSolutions);

        if (solutionCount > 0)
        {
            StateToSudoku(state, sudoku);
        }
        return solutionCount;
    }

    /// <summary>
    /// How many solutions the puzzle has — 0, 1, or 2 meaning "more than one" — with the same
    /// in-place contract as <see cref="Solve(MultiSudoku, int)"/> asked for two: the grid is filled
    /// in when there is exactly one.
    /// <para>
    /// <b>Why not just <c>Solve(sudoku, 2)</c>.</b> Proving there is no second solution means
    /// exhausting the search, and on a large figure with few clues that search does not end in any
    /// time worth waiting for: several advanced whirlwind puzzles run past five million nodes. So
    /// the question is put three ways, cheapest first:
    /// </para>
    /// <list type="number">
    /// <item>A brute-force search on a budget of <see cref="QuickCountBudget"/> nodes. On a 9x9 this
    /// is the whole answer, and an ambiguous puzzle is caught here on any figure, because a second
    /// solution turns up long before the search would have been exhausted.</item>
    /// <item>A human solve that is <b>sound on any grid</b>: the whole catalogue without the
    /// uniqueness techniques and without backtracking. Every step it takes removes only what no
    /// solution contains, so a solve that fills the grid has found the only one. Backtracking is out
    /// because it treats a trial that merely stalls as a failed one, and so can choose between two
    /// candidates that both lead to a solution.</item>
    /// <item>Only if that stalls, the full search, which is the honest last resort.</item>
    /// </list>
    /// </summary>
    /// <param name="cancellationToken">Reaches the search and the human solve alike.</param>
    public int CountSolutions(MultiSudoku sudoku, CancellationToken cancellationToken = default)
    {
        if (!sudoku.Proxy.Equals(_proxy))
            throw new ArgumentException("This solver is not configured for the structure of the given MultiSudoku");

        var start = StateFromSudoku(sudoku);

        var quick = new State(start);
        int count = Solve(ref quick, 2, cancellationToken, iterationLimit: QuickCountBudget);

        // Found two, which no budget can make untrue, or ran the whole search inside the budget.
        if (count == 2 || _iterationCount <= QuickCountBudget)
        {
            if (count == 1)
                StateToSudoku(quick, sudoku);
            return count;
        }

        var proof = new MultiSudoku(sudoku, "proof");
        var sound = new HumanStrategy(SolverStrategyLevel.Expert, includeBacktracking: false,
                                      assumeUnique: false)
        {
            Cancellation = cancellationToken
        };
        proof.Apply(sound);

        if (proof.SolutionState == SolutionState.Solved)
        {
            StateToSudoku(StateFromSudoku(proof), sudoku);
            return 1;
        }

        // sound steps that end in a contradiction have proved there is nothing to find
        if (proof.SolutionState == SolutionState.Invalid)
            return 0;

        var full = new State(start);
        count = Solve(ref full, 2, cancellationToken);

        if (count == 1)
            StateToSudoku(full, sudoku);
        return count;
    }

    /// <summary>
    /// Search nodes <see cref="CountSolutions"/> spends before asking the human solver instead.
    /// </summary>
    public const ulong QuickCountBudget = 100_000;

    /// <summary>
    /// Whether the given position solves itself with nothing but naked and hidden singles.
    /// <para>
    /// <b>A position that does is a proper puzzle, and this has proved it.</b> Every value a
    /// singles-only solve places was the only value that cell could take, so there was never a
    /// choice to make and there is no second solution to find. That is why the generator's digging
    /// loop never counts solutions: the check that decides whether a clue may come out is the same
    /// check that keeps the puzzle proper, and it costs a propagation rather than a brute-force
    /// search. On four overlapping grids that is the difference between a puzzle in milliseconds
    /// and a puzzle in minutes.
    /// </para>
    /// <para>
    /// It is a proof of uniqueness and nothing more. It is <b>not</b> the oracle for the easiest
    /// band, because the naked single it propagates is an intermediate technique: see
    /// <see cref="SolvableByHiddenSingles"/>, which the digging loop asks as well when the target
    /// is <c>Beginner</c>.
    /// </para>
    /// </summary>
    /// <param name="state">Read only — the propagation runs on a copy.</param>
    public bool SolvableBySingles(State state)
    {
        var probe = new State(state);

        if (!PropagateSingles(probe, out int nextCellIdx))
            return false;

        return nextCellIdx == -1 && probe.IsSolved();
    }

    /// <summary>
    /// Whether the position solves with hidden singles alone — which is the whole of the beginner
    /// band, and so the exact test for "a player needs no pencil marks for this".
    /// <para>
    /// A full house is a hidden single in the house with one cell left, and cross-hatching is one
    /// inside a block, so propagating hidden singles covers all three beginner techniques and
    /// nothing above them. The naked single is deliberately absent: it is the deduction that needs
    /// marks, which is why it scores 49 and sits in the intermediate band.
    /// </para>
    /// <para>
    /// This replaced a check on the mix of singles the ordinary propagation reported. That was an
    /// estimate, and once the naked single was re-scored it became a broken one:
    /// <see cref="PropagateSingles"/> sweeps naked singles first and exhaustively, so its count
    /// says which technique the propagation reached for rather than which one the puzzle needed,
    /// and holding that count to a beginner's effort ceiling would have stopped nearly every dig
    /// on its first removal. This asks the question directly instead, and costs one propagation.
    /// </para>
    /// </summary>
    /// <param name="state">Read only — the propagation runs on a copy.</param>
    public bool SolvableByHiddenSingles(State state)
    {
        var probe = new State(state);
        bool found;

        do
        {
            found = false;

            for (int partIdx = 0; partIdx < _structure.PartitionCount; partIdx++)
                foreach (var (symbol, cellIdx) in probe.GetHiddenSingles(partIdx))
                {
                    probe.SetValue(cellIdx, symbol);
                    found = true;
                }
        }
        while (found);

        return probe.IsSolved();
    }

    /// <summary>
    /// Creates an endless list of random Sudokus. Cells are referenced by name in
    /// givenClues and mask
    /// </summary>
    /// <param name="givenClues">Optional coordinates and values of already given clues</param>
    /// <param name="mask">Optional coordinates of cells that must be filled with a clue</param>
    /// <param name="cancellationToken">Abandons the search. See the overload below.</param>
    /// <returns></returns>
    public IEnumerable<MultiSudoku> CreateRandom(
        SymbolSet symbols,
        IList<(string cellName, Symbol s)> givenClues,
        IList<string> mask,
        CancellationToken cancellationToken = default)
    {
        var cellMap = _proxy.GetIndexMap<CellProxy>();
        var gc = givenClues == null ? null : givenClues.Select(x => (cellMap[x.cellName], x.s)).ToList();
        var m = mask == null ? null : mask.Select(x => cellMap[x]).ToList();

        return CreateRandom(symbols, gc, m, cancellationToken);
    }

    /// <summary>
    /// Creates an endless list of random Sudokus
    /// </summary>
    /// <param name="givenClues">Optional coordinates and values of already given clues</param>
    /// <param name="mask">Optional coordinates of cells that must be filled with a clue</param>
    /// <param name="cancellationToken">
    /// Abandons the search. How long this takes is not bounded by anything — a figure with a lot of
    /// shared cells can spend half a minute on one puzzle, and the caller is usually a person who
    /// can change their mind — so the loops that do the waiting check the token between attempts,
    /// and the brute-force solve underneath them checks it at every node of its recursion. That
    /// last one is what makes a stop prompt rather than nominal: on a 9x9 one solve is tens of
    /// milliseconds, and on four overlapping grids with a handful of clues it is minutes.
    /// </param>
    /// <returns></returns>
    public IEnumerable<MultiSudoku> CreateRandom(
        SymbolSet symbols,
        IList<(int cellIdx, Symbol s)>? givenClues = null,
        IList<int>? mask = null,
        CancellationToken cancellationToken = default)
    {
        // list of mask locations defined by linear index
        List<int> linMask = [.. (mask ?? [])];

        // list of predefined clue location and values, by linear index
        List<(int, int)> linGivenClues = (givenClues ?? []).Select(x => (x.cellIdx, (int)x.s)).ToList();

        State? validSudokuState = null;
        do
        {
            var state = new State(_structure);
            var clues = new Stack<(int cellIdx, byte value, State stateBefore)>();

            // Run loop setting more and more random values as clues until we 
            // have a Sudoku with exactly one solution (when success will be true)
            bool success = false;
            while (!success)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // find the next random empty cell
                (int cellIdx, int cellValue) = NextRandomCell(state, clues.Select(x => x.cellIdx).ToList(), linGivenClues, linMask);

                // set a random, still possible symbol in this cell
                bool foundValue = false;
                byte[] potentialValues = cellValue == -1 ? state.GetMarksSet(cellIdx) : [(byte)cellValue];
                _rand.Shuffle(potentialValues);
                foreach (byte value in potentialValues)
                {
                    clues.Push((cellIdx, value, new State(state)));
                    state.SetValue(cellIdx, value);
                    if (state.IsValid())
                    {
                        foundValue = true;
                        break;
                    }
                    else
                    {
                        state = clues.Peek().stateBefore;
                        clues.Pop();
                    }
                }

                // if setting a random value was not possible, remove the 
                // last two values we've set and reset the state to the previous 
                // state
                if (!foundValue)
                {
                    clues.Pop();
                    state = clues.Peek().stateBefore;
                    clues.Pop();
                }
                // otherwise check the number of solutions of the new Sudoku
                else
                {
                    // try to solve the Sudoku
                    var stateCopy = new State(state);
                    int solutionCount = Solve(ref stateCopy, 2, cancellationToken);
                    if (solutionCount == 1)
                    {
                        success = true;
                        validSudokuState = new State(state);
                    }
                    // if there are not more solutions, undo the last step
                    else if (solutionCount == 0)
                    {
                        clues.Pop();
                        state = clues.Peek().stateBefore;
                        clues.Pop();
                    }
                    // more than one solution -> continue setting clues
                }
            }

            // if we found a valid Sudoku, now try to remove clues as much as possible
            if (validSudokuState != null)
            {
                var protectedCells = linMask.Union(linGivenClues.Select(x => x.Item1)).ToHashSet();
                Minimize(ref validSudokuState, protectedCells, cancellationToken);

                MultiSudoku sudoku = new(_proxy, symbols, "");
                StateToSudoku(validSudokuState, sudoku);

                yield return sudoku;
            }
        }
        while (true);
    }

    /// <summary>
    /// Creates an endless list of random Sudokus of a given difficulty, by digging clues out of a
    /// complete grid and stopping the moment the puzzle reaches that difficulty.
    /// <para>
    /// <b>Why this exists at all.</b> <see cref="CreateRandom"/> ends in <c>Minimize</c>, so every
    /// puzzle it makes is minimal — no clue in it is redundant, which is the hardest a given
    /// solution grid can be presented. Asking it for an easy puzzle therefore meant making minimal
    /// puzzles until a gentle one happened along, and on a figure of four overlapping grids one
    /// attempt is minutes. Here the difficulty is the stopping rule instead: clues come out while
    /// the puzzle is still below the band and the digging ends at the first removal that reaches
    /// it. A puzzle that can be dug to minimality inside its band still is — which is why an
    /// advanced puzzle usually comes out minimal and a beginner one does not come close.
    /// </para>
    /// <para>
    /// <b>Two oracles, because one of them is nearly free.</b> The first pass asks only whether the
    /// puzzle still solves on singles alone (<see cref="SolvableBySingles"/>), which costs a
    /// propagation and, being a proof of uniqueness, replaces the brute-force solution count
    /// entirely. That strips the great bulk of the clues at no real cost on any geometry. Only the
    /// last few removals — the ones that carry the puzzle up into a band above the singles — are
    /// put to the human solver, and that pass stops at the first one that lands.
    /// </para>
    /// <para>
    /// <b>The human oracle never assumes the answer it is supposed to be establishing.</b> A human
    /// solve that finishes is a proof of uniqueness only if every step in it was sound on any grid,
    /// and the unique rectangles and BUG are not: they argue from there being one solution, so on an
    /// ambiguous trial they eliminate one of its solutions and finish anyway. Trusting such a solve
    /// is how 156 "advanced" puzzles were stored with two solutions — the cheapest way into the band
    /// was to make the puzzle ambiguous and let a unique rectangle paper over it. So the oracle is
    /// built without them, and a finished trial is proper by construction.
    /// </para>
    /// <para>
    /// <b>The level measured here is the level that will be stored</b>, below the advanced band
    /// exactly and inside it very nearly. The oracle is held to <paramref name="target"/> while the
    /// rating taken afterwards sees the whole catalogue: <c>MetaStrategy</c> applies the cheapest
    /// technique that fires and starts over, so a larger catalogue only offers alternatives that are
    /// never reached. The one exception is the uniqueness techniques, which are advanced and so can
    /// be reached once the solve is in that band — but only there, so a puzzle the oracle calls
    /// advanced is still advanced when rated with them, and the rating is then of a puzzle known to
    /// be proper. Whatever does disagree is caught by the caller rating it before it is kept.
    /// </para>
    /// </summary>
    /// <param name="target">
    /// The level to aim at. <c>Expert</c> is accepted but is usually the wrong tool: an expert
    /// puzzle wants to be minimal, which is what <see cref="CreateRandom"/> already makes.
    /// </param>
    /// <param name="options">Null for <see cref="TargetOptions.Default"/>.</param>
    /// <param name="cancellationToken">
    /// Abandons the search. Unlike <see cref="CreateRandom"/> this loop holds no brute-force solve,
    /// so a stop lands on the next trial rather than at the end of a solution count — on a large
    /// figure, the difference between a moment and minutes.
    /// </param>
    public IEnumerable<MultiSudoku> CreateTargeted(
        SymbolSet symbols,
        SolverStrategyLevel target,
        TargetOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (target is SolverStrategyLevel.Undefined or SolverStrategyLevel.Machine)
            throw new ArgumentException($"{target} is not a difficulty a puzzle can be dug to.",
                                        nameof(target));

        options ??= TargetOptions.Default;

        if (options.MaxTries < 1)
            throw new ArgumentException("A puzzle needs at least one try.", nameof(options));

        int floor = options.GivenFloor(_structure.CellCount);

        // One catalogue for the whole sequence: building a HumanStrategy is reflection over every
        // technique in the assembly, and a solve clears its own path before it starts.
        //
        // Without the uniqueness techniques, because every trial is a position not yet known to be
        // proper — deciding that is the oracle's job. See the remarks above.
        var oracle = new HumanStrategy(target, includeBacktracking: false, assumeUnique: false)
        {
            Cancellation = cancellationToken
        };

        while (true)
        {
            State? best = null;
            var bestLevel = SolverStrategyLevel.Undefined;

            for (int attempt = 0; attempt < options.MaxTries; attempt++)
            {
                var (dug, level) = DigToTarget(symbols, target, options, floor, oracle,
                                               cancellationToken);

                // the closest miss so far, in case every try misses
                if (best is null || level > bestLevel)
                {
                    best = dug;
                    bestLevel = level;
                }

                if (level == target)
                    break;
            }

            MultiSudoku sudoku = new(_proxy, symbols, "");
            StateToSudoku(best!, sudoku);

            yield return sudoku;
        }
    }

    #endregion
    #region Protected Methods

    /// <summary>
    /// Recursive Solver called by Solve(sudoku), but based on State
    /// </summary>
    /// <param name="cancellationToken">
    /// Abandons the search. The granularity is one node of the recursion, which is a sweep for
    /// singles over every cell — so a flag read against it costs nothing, and it is the only place
    /// a stop can land: on a figure with four overlapping grids and a handful of clues, counting
    /// the solutions of one candidate is minutes, and both the generator and the minimiser spend
    /// their whole time in here.
    /// </param>
    /// <param name="randomize">
    /// Shuffles the candidates at every branch, so that a position with more than one solution does
    /// not always come back with the same one. Off everywhere but in
    /// <see cref="RandomSolution"/>: for counting solutions the order cannot matter, and for
    /// solving a proper puzzle there is nothing to choose between.
    /// </param>
    /// <param name="iterationLimit">
    /// Gives up after this many branch nodes and reports what it found so far, or runs to the end
    /// when 0. A search that gives up looks exactly like one that found nothing, which is what the
    /// caller wants: <see cref="RandomSolution"/> answers a budget overrun by starting again
    /// somewhere else rather than by waiting.
    /// </param>
    protected int Solve(ref State state, int maxSolutions = 2,
                        CancellationToken cancellationToken = default,
                        bool randomize = false, ulong iterationLimit = 0)
    {
        var solutions = new List<State>();
        _iterationCount = 0;
        RecursiveSolve(state, solutions, maxSolutions, cancellationToken, randomize, iterationLimit);

        if (solutions.Count > 0)
            state = solutions[0];

        return solutions.Count;
    }

    #endregion
    #region Private Methods

    /// <summary>
    /// Recursive part of the solver. Adds solutions found to the solutions list, 
    /// starts at the given state. Aborts once solutions contains maxSolutions
    /// elements
    /// </summary>
    /// <param name="currentState"></param>
    /// <param name="solutions"></param>
    /// <param name="maxSolutions"></param>
    private void RecursiveSolve(State currentState, List<State> solutions, int maxSolutions,
                                CancellationToken cancellationToken = default,
                                bool randomize = false, ulong iterationLimit = 0)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (solutions.Count >= maxSolutions)
            return;

        // out of budget: unwind and report whatever was found, which is usually nothing
        if (iterationLimit != 0 && _iterationCount > iterationLimit)
            return;

        // fill everything that is forced, and find the cell to branch on if anything is left
        if (!PropagateSingles(currentState, out int nextCellIdx))
            return;

        if (!currentState.IsValid())
            return;

        // no more cells? add the solution and return
        if (nextCellIdx == -1)
        {
            solutions.Add(currentState);
        }
        // otherwise, start recursion
        // try each possible candidate for the next cell
        else
        {
            byte[] candidates = currentState.GetMarksSet(nextCellIdx);
            if (randomize)
                _rand.Shuffle(candidates);

            foreach (byte symbol in candidates)
            {
                var newState = new State(currentState);
                newState.SetValue(nextCellIdx, symbol);
                _iterationCount++;
                if (IterationCount == 5_000_000)
                    Console.WriteLine("Iteration count exceeded 5_000_000");

                RecursiveSolve(newState, solutions, maxSolutions, cancellationToken,
                               randomize, iterationLimit);
            }
        }
    }

    /// <summary>
    /// Fills every cell the position forces, over and over until nothing more is forced.
    /// <para>
    /// The two deductions that need no search: a cell with one candidate left (a naked single) and
    /// a symbol with one cell left in a partition (a hidden single). Either one can create more of
    /// both, so the two sweeps repeat until a pass changes nothing.
    /// </para>
    /// <para>
    /// This is the brute-force solver's first move at every node, and it is also the whole of the
    /// difficulty oracle the generator digs with — see <see cref="SolvableBySingles"/>. One
    /// implementation for both, because a difference between them would be a puzzle that rates
    /// differently from how it solves.
    /// </para>
    /// </summary>
    /// <param name="state">Mutated in place: this is the propagation, not a report about it.</param>
    /// <param name="nextCellIdx">
    /// The open cell with the fewest candidates — where a search would branch — or -1 when the
    /// position is full. Read off the last sweep, which by definition placed nothing.
    /// </param>
    /// <returns>
    /// False when the position contradicts itself — an open cell with no candidate left. The state
    /// is then half-propagated and fit only to be thrown away.
    /// </returns>
    private bool PropagateSingles(State state, out int nextCellIdx)
    {
        bool foundNakedSingle;
        bool foundHiddenSingle;

        nextCellIdx = -1;

        do
        {
            int minMarksSet = int.MaxValue;
            nextCellIdx = -1;
            foundNakedSingle = false;

            // cycle through all open cells, find naked singles and set them
            for (int cellIdx = 0; cellIdx < _structure.CellCount; cellIdx++)
            {
                if (state.GetValue(cellIdx) == 0)
                {
                    int marks = state.MarkCount(cellIdx);

                    // an open cell with no possible marks > inconsistent, go back
                    if (marks == 0)
                    {
                        return false;
                    }
                    // we found a naked single: set the value
                    else if (marks == 1)
                    {
                        state.SetValue(cellIdx, state.SingleMark(cellIdx));
                        foundNakedSingle = true;
                    }
                    // we found the cell with the fewest marks set so far. This is a
                    // candidate to start the recursion
                    else if (marks < minMarksSet)
                    {
                        minMarksSet = marks;
                        nextCellIdx = cellIdx;
                    }
                }
            }

            // detect hidden singles and set them
            int foundHiddenSingles = 0;
            for (int partIdx = 0; partIdx < _structure.PartitionCount; partIdx++)
            {
                foreach (var (symbol, cellIdx) in state.GetHiddenSingles(partIdx))
                {
                    state.SetValue(cellIdx, symbol);
                    foundHiddenSingles++;
                }
            }
            foundHiddenSingle = foundHiddenSingles > 0;
        }
        while (foundNakedSingle || foundHiddenSingle);

        return true;
    }

    /// <summary>
    /// One complete attempt at a puzzle of the wanted level: a fresh solution grid, dug down.
    /// <para>
    /// Returns the level it actually reached, which is the target when the dig landed and one band
    /// below it when the grid ran out of removable clues first. The caller decides what to do with
    /// a miss; this only reports it.
    /// </para>
    /// </summary>
    private (State state, SolverStrategyLevel level) DigToTarget(
        SymbolSet symbols, SolverStrategyLevel target, TargetOptions options, int floor,
        HumanStrategy oracle, CancellationToken cancellationToken)
    {
        State dug = RandomSolution(options, cancellationToken);

        int[] cells = [.. Enumerable.Range(0, _structure.CellCount)];
        _rand.Shuffle(cells);

        // What came out, newest first. Only needed for the correction below, which is the one place
        // a clue ever goes back in.
        var removed = new Stack<(int cell, byte value)>();

        // -- the cheap pass: everything that can come out and leave a singles-only puzzle --------
        foreach (int cell in cells)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (dug.CountNonEmptyCells() <= floor)
                break;

            byte value = dug.GetValue(cell);
            if (value == 0)
                continue;

            State trial = new(dug);
            trial.SetValue(cell, 0);

            if (!SolvableBySingles(trial))
                continue;

            // Only the easiest band is held to what it promises. A beginner puzzle is one a player
            // can solve without keeping pencil marks, so the removal has to leave it solvable by
            // hidden singles alone. Above the band the singles pass is not trying to produce the
            // puzzle, only to get cheaply to the point where the real oracle has little left to do.
            if (target == SolverStrategyLevel.Beginner && !SolvableByHiddenSingles(trial))
                continue;

            dug = trial;
            removed.Push((cell, value));
        }

        // -- the correction: the singles measure is an estimate, so check it and back off --------
        // Above the beginner band the singles pass is an estimate and errs towards calling a puzzle
        // hard, so this usually does nothing. When it does fire, the only way back down is to put a
        // clue in: no removal ever makes a puzzle easier.
        var level = Measure(symbols, dug, oracle);
        while (level > target && removed.Count > 0)
        {
            var (cell, value) = removed.Pop();
            dug.SetValue(cell, value);
            level = Measure(symbols, dug, oracle);
        }

        // -- the exact pass: walk up into the band and stop on arrival --------------------------
        if (level < target)
        {
            foreach (int cell in cells)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (dug.CountNonEmptyCells() <= floor)
                    break;

                byte value = dug.GetValue(cell);
                if (value == 0)
                    continue;

                State trial = new(dug);
                trial.SetValue(cell, 0);

                // Either the oracle could not finish — the removal needs something above the target
                // — or it finished at a level past it. Both are the same answer: keep the clue.
                var trialLevel = Measure(symbols, trial, oracle);
                if (trialLevel > target)
                    continue;

                dug = trial;
                level = trialLevel;

                if (level == target)
                    break;
            }
        }

        return (dug, level);
    }

    /// <summary>
    /// What the human solver makes of a position, or <c>Machine</c> when it cannot finish it —
    /// which for an oracle held to one level means "harder than that level", and compares as such.
    /// </summary>
    private SolverStrategyLevel Measure(SymbolSet symbols, State state, HumanStrategy oracle)
    {
        MultiSudoku sudoku = new(_proxy, symbols, "");
        StateToSudoku(state, sudoku);
        sudoku.Apply(oracle);

        return sudoku.SolutionState == SolutionState.Solved
            ? SolveMetrics.From(oracle).Level
            : SolverStrategyLevel.Machine;
    }

    /// <summary>
    /// A complete, valid grid with nothing in particular about it — the raw material every dug
    /// puzzle is cut from.
    /// <para>
    /// The search is the ordinary one with its branch order shuffled, because without that an empty
    /// board has no cell with fewer candidates than any other and the "first" solution of one is
    /// always the same grid. A run that spends its budget is abandoned rather than finished: on
    /// overlapping grids an unlucky opening can commit the search to a branch that cannot be
    /// completed, and starting again with a different order costs less than proving that.
    /// </para>
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Every restart spent its budget. A figure that does this cannot be generated for at all, and
    /// saying so is more use than going on.
    /// </exception>
    private State RandomSolution(TargetOptions options, CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < options.MaxFillRestarts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            State state = new(_structure);
            if (Solve(ref state, 1, cancellationToken,
                      randomize: true, iterationLimit: options.FillIterationBudget) == 1)
            {
                return state;
            }
        }

        throw new InvalidOperationException(
            $"Could not fill a complete grid of this shape in {options.MaxFillRestarts} attempts " +
            $"of {options.FillIterationBudget} steps each.");
    }

    /// <summary>
    /// Creates a structure and state instance from a given Sudoku
    /// </summary>
    private State StateFromSudoku(MultiSudoku sudoku)
    {
        var state = new State(_structure);
        for (int cellIdx = 0; cellIdx < _structure.CellCount; cellIdx++)
        {
            var value = (byte)sudoku.Cells[cellIdx].Value.Index;
            state.SetValue(cellIdx, value);
        }
        return state;
    }

    /// <summary>
    /// Loads the given state into the given Sudoku
    /// </summary>
    /// <param name="state"></param>
    /// <param name="sudoku"></param>
    private static void StateToSudoku(State state, MultiSudoku sudoku)
    {
        for (int cellIdx = 0; cellIdx < state.Structure.CellCount; cellIdx++)
            sudoku.Cells[cellIdx].Value = sudoku.Symbols[state.GetValue(cellIdx)];
    }

    /// <summary>
    /// Returns the next linear cell index to fill.
    /// This function is intended to be called many times, each time returning an 
    /// additional clue. Return values are taken in this order:
    /// - All linGivenClues values are returned first, until all are used
    /// - All linMask positions, until they are used up
    /// - Further random empty positions of the state
    /// Used by CreateRandom()
    /// </summary>
    /// <param name="state">Current Sudoku state</param>
    /// <param name="clues">Clues already set (if any)</param>
    /// <param name="linGivenClues">Clue position and values given that must be used (linear index, value)</param>
    /// <param name="linMask">List of position (linear indexes) where random clues must be placed</param>
    /// <returns>linear index of next clue and optional value if it is from linGivenClues, otherwise -1</returns>
    private (int linIdx, int value) NextRandomCell(State state, List<int> clues, List<(int, int)> linGivenClues, List<int> linMask)
    {
        // if there are no empty cells left, return immediately
        if (clues.Count == _structure.CellCount)
        {
            return (-1, -1);
        }
        // return an index from the given clues
        else if (clues.Count < linGivenClues.Count)
        {
            return linGivenClues[clues.Count];
        }
        // return the next cell from the mask
        else if (clues.Count < linGivenClues.Count + linMask.Count)
        {
            return (linMask[clues.Count - linGivenClues.Count], -1);
        }
        else
        {
            // random index for next cell, must be an empty cell
            int nextCellIdx;

            do nextCellIdx = _rand.Next(0, _structure.CellCount);
            while (state.GetValue(nextCellIdx) != 0);

            return (nextCellIdx, -1);
        }
    }

    /// <summary>
    /// Turns the given Sudoku into a minimal Sudoku.
    /// A minimal Sudoku will have more than 1 Solution if any of the clues is removed.
    /// The given initial state must be a valid Sudoku with exactly one solution
    /// <para>
    /// <b>One pass over the clues is enough.</b> Taking a clue out can only ever admit more
    /// solutions, never fewer, so a clue that could not be removed from this puzzle cannot be
    /// removed from any smaller one either — non-removability survives every later removal. A
    /// single shuffled pass therefore ends on a puzzle where nothing is removable, which is what
    /// minimal means. This used to restart the pass after every successful removal, which reached
    /// an equally minimal puzzle at a cost of one brute-force solve per clue <i>per removal</i>
    /// rather than one per clue. That is the whole quadratic term, and on a figure where a single
    /// solution count runs for seconds it was most of what generating a puzzle cost.
    /// </para>
    /// </summary>
    private void Minimize(ref State sudokuState, HashSet<int> protectedCells,
                          CancellationToken cancellationToken = default)
    {
        // Snapshotted before the walk rather than re-read during it: every cell in it is a clue
        // now, and the only thing the loop does to a clue is remove the one it is looking at.
        int[] clueCells = sudokuState.GetNonEmptyCells();
        _rand.Shuffle(clueCells);

        foreach (var cell in clueCells)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (protectedCells.Contains(cell))
                continue;

            State smaller = new(sudokuState);
            smaller.SetValue(cell, 0);

            State copyOfSmaller = new(smaller);
            int smallerSolutionCount = Solve(ref copyOfSmaller, 2, cancellationToken);
            if (smallerSolutionCount == 1)
                sudokuState = smaller;
        }
    }

    #endregion
}
