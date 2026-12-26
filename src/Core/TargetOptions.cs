namespace SudokuLib;

/// <summary>
/// The knobs on <see cref="SimpleMultiSolver.CreateTargeted"/> — how hard a dug puzzle is allowed
/// to get, and how long the digger may spend trying.
/// <para>
/// A difficulty is a constraint on the digging rather than a filter on the result. The generator
/// used to make a minimal puzzle and measure it afterwards, which meant a difficulty could only be
/// waited for: a minimal puzzle is the hardest presentation of its solution grid, and anything
/// gentler than that was whatever happened to fall out. Digging to a target inverts it — the
/// puzzle stops shedding clues at the moment it reaches the wanted band, so what is left is the
/// easiest puzzle in that band rather than the hardest one below it.
/// </para>
/// </summary>
public sealed record TargetOptions
{
    #region Public properties and methods

    /// <summary>
    /// Stop digging at this many clues, whatever the difficulty band would still allow. Null for
    /// no floor, which is the usual case — the band is the interesting constraint and this is the
    /// blunt one, for a caller who wants a particular look.
    /// </summary>
    public int? TargetGivens { get; init; }

    /// <summary>
    /// The same floor as <see cref="TargetGivens"/>, as a fraction of the cells. The form that
    /// carries between geometries: 0.45 means the same thing on a 9x9 and on a five-grid cross,
    /// where the absolute count does not.
    /// </summary>
    public double? MinGivenFraction { get; init; }

    /// <summary>
    /// How many solution grids to dig before giving up and handing back the closest attempt.
    /// <para>
    /// A dig can run out of clues without reaching its band — the puzzle stays a level too easy and
    /// nothing left in it can come out. That is not a failure of the digger but a fact about the
    /// grid it started from, so the answer is another grid. The sequence yields the near miss
    /// rather than stalling on it: the caller measures everything it is given anyway, and a
    /// generator that silently never returns is the one thing worse than one that misses.
    /// </para>
    /// </summary>
    public int MaxTries { get; init; } = 8;

    /// <summary>
    /// Branch nodes one attempt at filling an empty grid may spend before it is abandoned and
    /// restarted with a fresh value order. Overlapping grids couple through their shared blocks, so
    /// an unlucky opening can send the fill a long way down a branch that cannot be completed;
    /// starting again somewhere else costs less than finishing the search.
    /// </summary>
    public ulong FillIterationBudget { get; init; } = 250_000;

    /// <inheritdoc cref="FillIterationBudget"/>
    public int MaxFillRestarts { get; init; } = 20;

    /// <summary>The ordinary settings: the band decides, nothing else.</summary>
    public static TargetOptions Default { get; } = new();

    /// <summary>
    /// The fewest clues a dig may leave on a board of <paramref name="cellCount"/> cells, from
    /// whichever of the two floors was set. 0 when neither was.
    /// </summary>
    public int GivenFloor(int cellCount) => Math.Max(
        TargetGivens ?? 0,
        MinGivenFraction is double fraction ? (int)Math.Ceiling(fraction * cellCount) : 0);

    #endregion
}
