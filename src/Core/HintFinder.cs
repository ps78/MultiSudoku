namespace SudokuLib;

/// <summary>
/// One deduction offered as a hint: the technique, and the cells it changes with the symbols
/// involved — the value placed for a <see cref="StrategyType.Cell"/> step, the candidates removed
/// for a <see cref="StrategyType.PencilMark"/> one.
/// </summary>
/// <param name="Pattern">The instance the changes come from — the premise the Learn pages draw,
/// which is what the player's "More…" shows. Null for a technique that reports no evidence.</param>
public sealed record HintStep(ISolverStrategy Strategy, IReadOnlyList<CellSymbolGroup> Changes,
                              PatternInstance? Pattern = null);

/// <summary>
/// What a hint has to say. At most one of the three is filled, in this order of precedence: a
/// wrong value, then marks that have lost the answer, then a deduction.
/// </summary>
/// <param name="WrongValues">Cells holding a value the solution does not.</param>
/// <param name="MissingCandidates">Cells whose marks no longer include the answer. Only the cell
/// is named: the missing symbol <i>is</i> the answer.</param>
public sealed record HintFinding(HintStep? Step, IReadOnlyList<int> WrongValues, IReadOnlyList<int> MissingCandidates);

/// <summary>
/// What would help next on a board in progress.
/// <para>
/// The engine half of the player's Hint button, kept here rather than in the API so that the
/// server and the browser's copy of the engine (src/Wasm) give the same answer to the same board.
/// Validating the request and finding the solution are the caller's: the server rents a solver
/// from its pool, the browser has one of its own.
/// </para>
/// <para>
/// The deduction is made from the player's own marks, not from candidates re-derived from the
/// values: those have every elimination the player already made put back, so the cheapest
/// technique on them is usually one the player has long since used — a hidden pair offered on
/// cells already marked down to the pair. And because the marks are what it reasons from, they are
/// checked first: a mark rubbed out that the solution needs would let a technique prove something
/// false. So is every value, since the candidates around a wrong value are wrong too.
/// </para>
/// </summary>
public static class HintFinder
{
    #region Public properties and methods

    /// <summary>
    /// The hint for a board, or null when nothing is wrong with it and no technique up to
    /// <paramref name="level"/> applies.
    /// </summary>
    /// <param name="sudoku">The board, built from <paramref name="values"/>. Reasoned on in place.</param>
    /// <param name="values">The board's values in cell-id order, as it was built from.</param>
    /// <param name="solution">The puzzle's solution in cell-id order, or null to take the board and
    /// the marks on trust.</param>
    /// <param name="marks">One entry per cell holding the symbols the player has marked there; an
    /// empty entry is a cell they have not written in, and keeps the engine's candidates. Null
    /// means no marks at all. Assumed already checked against the geometry.</param>
    public static HintFinding? Find(MultiSudoku sudoku, string values, string? solution,
                                    IReadOnlyList<string>? marks,
                                    SolverStrategyLevel level = SolverStrategyLevel.Expert)
    {
        if (solution is not null)
        {
            List<int> wrong = [.. sudoku.Cells
                .Where(c => !c.Empty && c.Value.Value != solution[c.Id])
                .Select(c => c.Id)];

            if (wrong.Count > 0)
                return new HintFinding(null, wrong, []);

            // a cell with no marks is one the player has not written in yet, not one they emptied
            List<int> missing = marks is null ? [] : [.. sudoku.Cells
                .Where(c => c.Empty && marks[c.Id].Length > 0 && !marks[c.Id].Contains(solution[c.Id]))
                .Select(c => c.Id)];

            if (missing.Count > 0)
                return new HintFinding(null, [], missing);
        }

        // Narrowing only: a mark the engine rules out — a symbol a peer already holds — is dropped,
        // and a cell without marks keeps everything the engine derives.
        if (marks is not null)
            Position.Restore(sudoku, values,
                             [.. marks.Select(m => m.Length == 0 ? PositionSnapshot.AllCandidates : m)]);

        var step = NextStep(sudoku, level);
        return step is null ? null : new HintFinding(step, [], []);
    }

    #endregion

    #region Private and protected members

    /// <summary>
    /// The first instance of the cheapest technique that applies.
    /// <para>
    /// One instance, not everything the technique does: the base class repeats a technique until
    /// it stops finding anything, so its update list can hold several patterns from across the
    /// board — the later ones found on a board the earlier ones had already changed. A hint is one
    /// thing to look for. A technique that reports no evidence falls back to all it changed.
    /// </para>
    /// </summary>
    private static HintStep? NextStep(MultiSudoku sudoku, SolverStrategyLevel level)
    {
        var collector = new EvidenceCollector();

        foreach (var strategy in StrategyFactory.Create(maxLevel: level).WithEvidence(collector))
        {
            collector.Clear();

            var updates = sudoku.Apply(strategy);
            if (updates.Count == 0)
                continue;

            var first = collector.Instances.FirstOrDefault(
                i => i.Eliminations.Count > 0 || i.Placements.Count > 0);

            if (first is null)
                return new HintStep(strategy, updates);

            return new HintStep(strategy,
            [
                .. first.Placements.Select(p => new CellSymbolGroup(p.Cell, [p.Symbol])),
                .. first.Eliminations,
            ], first);
        }

        return null;
    }

    #endregion
}
