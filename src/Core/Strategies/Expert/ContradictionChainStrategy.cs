namespace SudokuLib.Strategies.Expert;

/// <summary>
/// Assume a candidate, follow the easy consequences, and see whether the grid breaks. If it does,
/// the candidate was impossible and can go.
///
/// <para>
/// This is the technique everything else in the catalogue was working around. Solving the bundled
/// <c>top1465</c> corpus with techniques alone stalls on 831 of its 1 465 puzzles, and every one of
/// the 660 that the guessing fallback rescues needs exactly one assumption — the shape of a missing
/// technique rather than of a missing search. Testing each stalled position for a candidate whose
/// assumption breaks the grid finds one in 86% of all of them, propagating with nothing harder than
/// singles, locked candidates and pairs.
/// </para>
///
/// <para>
/// The propagation is deliberately restricted to those seven techniques. That is
/// what makes this a technique a person can carry out — <i>if r4c7 were a 6, then r4c2 is the only
/// place left for a 6 in that row, and then r9c2 has nothing it can hold</i> — rather than a search
/// with a solver inside it. Allowing the whole catalogue to propagate would raise the hit rate from
/// 86% to 97% and would be a different, much less honest, claim.
/// </para>
///
/// <para>
/// It is <b>strictly stronger than <see cref="SingleBacktrackingStrategy"/></b>, which needs one
/// branch of a bi-value cell to solve the puzzle outright and learns nothing from a branch that
/// merely contradicts. That is why 171 puzzles in the same corpus defeat the fallback while a
/// contradiction is available in 64% of them.
/// </para>
///
/// <para>
/// Whole-MultiSudoku by scope: it argues from nothing but "this grid is now impossible", which the
/// solution state answers across every partition of every grid at once. There is no geometry in the
/// rule to get wrong on an overlap.
/// </para>
///
/// <para>
/// Scored 500, HoDoKu's value for a forcing chain. HoDoKu files that under last resort rather than
/// among the techniques, and the same reservation applies here: it is the most expensive thing in
/// the catalogue and the least like the others. It is still a proof, which the fallback below it
/// is not.
/// </para>
///
/// https://www.sudokuwiki.org/Forcing_Chains
/// </summary>
public class ContradictionChainStrategy() :
    StrategyBase("Contradiction chain", StrategyType.PencilMark, SolverStrategyLevel.Expert, 500,
                 true, false)
{
    #region Fields

    /// <summary>
    /// Highest technique score the propagation may use: singles, locked candidates and the pairs.
    /// <para>
    /// A ceiling rather than a level, because the set is chosen for what a person can carry out in
    /// their head and the levels are free to be re-drawn around it. They have been: these seven
    /// techniques were all <c>Beginner</c> when the 86% figure above was measured, and the band was
    /// later narrowed to the singles alone. Naming the level here would have quietly halved the
    /// technique's reach and changed nothing that says so.
    /// </para>
    /// </summary>
    private const int PropagationCeiling = 70;

    /// <summary>
    /// What follows from an assumption. Restricted on purpose — see the type comment and
    /// <see cref="PropagationCeiling"/> — and kept because a solve makes hundreds of assumptions and
    /// each would otherwise rebuild the set from scratch.
    /// <para>
    /// Built on first use rather than in the constructor, and that is load-bearing.
    /// <see cref="StrategyFactory.Create"/> instantiates every strategy and filters by level
    /// afterwards, because a level is an instance property and cannot be read off a type. So
    /// building even a beginner-only <see cref="HumanStrategy"/> constructs one of these, and doing
    /// that from this constructor is unbounded recursion — the stack overflow is immediate and the
    /// message says nothing about levels.
    /// </para>
    /// </summary>
    private MetaStrategy? _consequences;

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Most assumptions to test before giving up, as <c>MaxChains</c> is for the chain strategies.
    /// A stalled 9x9 offers around two hundred candidates and a 5-cross five times that, and every
    /// one of them costs a propagation, so the search needs a ceiling rather than a promise.
    /// </summary>
    public int MaxAssumptions { get; set; } = 600;

    #endregion
    #region Private and protected members

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        int examined = 0;

        // Fewest candidates first. A bi-value cell is where a refutation is both cheapest to reach
        // and worth most, since disproving one of two candidates proves the other outright - and it
        // is where a person would look. Ties keep cell order so a solve is reproducible.
        var cells = sudoku.Cells
            .Where(c => c.Empty && c.PencilMarks.CountSet > 1)
            .OrderBy(c => c.PencilMarks.CountSet)
            .ToArray();

        foreach (var cell in cells)
        {
            foreach (var symbol in cell.PencilMarks.GetMarksSet().ToArray())
            {
                if (examined++ >= MaxAssumptions)
                    return;

                if (!Refutes(sudoku, cell, symbol, out Cell? emptied))
                    continue;

                int mark = updated.Count;

                cell.PencilMarks.Clear(symbol);
                updated.Add((cell, [symbol]));

                // The two ways a grid can break read differently, and saying "no candidate at all"
                // about a duplicated symbol would be a lie about what the reader is looking at.
                string consequence = emptied is null
                    ? "put the same symbol twice in one house"
                    : $"leave {emptied.Name} with no candidate at all";

                List<CellNote> annotated =
                [
                    new(cell, EvidenceRole.Pivot, "the cell the assumption is made in"),
                ];

                if (emptied is not null)
                    annotated.Add(new(emptied, EvidenceRole.Witness, "left with nothing it can hold"));

                Report(new PatternInstance(this)
                {
                    Cells = [.. annotated],
                    Candidates = [new(cell, symbol, EvidenceRole.Target, "assumed, and refuted")],
                    Eliminations = [.. updated.Skip(mark)],
                    Note = $"Assume {cell.Name} is {symbol.Value}. Singles and locked candidates then "
                         + $"{consequence}, so {cell.Name} is not {symbol.Value}.",
                });

                // One deduction is enough. This is the dearest technique in the catalogue and the
                // elimination has probably freed something far cheaper, so hand control back rather
                // than carry on assuming.
                return;
            }
        }
    }

    /// <summary>
    /// Whether assuming <paramref name="symbol"/> in <paramref name="cell"/> breaks the grid, and
    /// which cell shows it.
    /// <para>
    /// The board is rewound either way, so this leaves no trace of the assumption whether it held or
    /// not — the same <see cref="MultiSudoku.GetState"/> contract the backtracking fallback and the
    /// option counter both rely on.
    /// </para>
    /// </summary>
    /// <param name="emptied">
    /// The cell the assumption left with no candidate, or null when the grid broke the other way -
    /// by putting a symbol twice in one house, which is nobody's cell in particular.
    /// </param>
    private bool Refutes(MultiSudoku sudoku, Cell cell, Symbol symbol, out Cell? emptied)
    {
        var save = sudoku.GetState();

        cell.Value = symbol;
        sudoku.Apply(_consequences ??= new MetaStrategy(
            "Contradiction chain consequences",
            StrategyFactory.Create().Where(s => s.Priority <= PropagationCeiling),
            1, false));

        // A cell with no value and no candidate left is the contradiction a person actually sees.
        // An invalid state - the same symbol twice in a house - is the other way it can show, and
        // costs nothing to check.
        emptied = sudoku.Cells.FirstOrDefault(c => c.Empty && c.PencilMarks.CountSet == 0);
        bool refuted = emptied is not null || sudoku.SolutionState == SolutionState.Invalid;

        sudoku.RestoreState(save);

        // The cell survives the rewind - restoring writes over the cells rather than replacing them
        // - so what is named here is a cell the reader can find on the board as it now stands.
        return refuted;
    }

    #endregion
}
