namespace SudokuLib.Data.Constraints;

/// <summary>
/// What a <see cref="PuzzleConstraint"/> attaches to.
/// </summary>
public enum ConstraintTarget
{
    /// <summary>A set or path of cells inside the grid: a cage, a thermometer, a line.</summary>
    Cells,

    /// <summary>A clue outside the grid addressing a partition: sandwich, skyscraper, little killer.</summary>
    Anchor
}

/// <summary>
/// One known constraint kind and the two things the store has to know about it.
/// </summary>
/// <param name="Slug">The value stored in <see cref="PuzzleConstraint.Kind"/>.</param>
/// <param name="Target">Whether the constraint covers cells or hangs off the grid's edge.</param>
/// <param name="Ordered">
/// Whether the order of <see cref="PuzzleConstraint.Cells"/> is part of what the constraint means. A
/// thermometer read backwards is a different thermometer; a cage listed in a different order is the
/// same cage. This is what lets <see cref="PuzzleContentHash"/> canonicalise without destroying
/// meaning.
/// </param>
public readonly record struct ConstraintKind(string Slug, ConstraintTarget Target, bool Ordered);

/// <summary>
/// The constraint kinds the data model knows about.
/// <para>
/// This is a registry, not a rulebook: nothing here says how to <i>solve</i> a constraint, only what
/// shape it has in storage. That separation is what lets a Killer puzzle be imported, listed and
/// drawn while <see cref="PuzzleType.Solvable"/> is still false.
/// </para>
/// <para>
/// An unknown kind is treated as ordered. That is the conservative direction: assuming order matters
/// can only split two puzzles that are in fact the same, while assuming it does not could merge two
/// that differ, and a wrongly merged puzzle is data loss.
/// </para>
/// </summary>
public static class ConstraintKinds
{
    #region Fields

    /// <summary>
    /// Order-sensitivity is a claim about the rule, not about how it is drawn: a palindrome, a
    /// whisper line and a renban read the same in both directions, so reversing one does not make a
    /// different puzzle, while a thermometer's bulb and an arrow's circle fix an end.
    /// </summary>
    private static readonly ConstraintKind[] _all =
    [
        // regions and paths
        new("killer-cage",   ConstraintTarget.Cells,  Ordered: false),
        new("thermo",        ConstraintTarget.Cells,  Ordered: true),
        new("arrow",         ConstraintTarget.Cells,  Ordered: true),
        new("palindrome",    ConstraintTarget.Cells,  Ordered: false),
        new("renban",        ConstraintTarget.Cells,  Ordered: false),
        new("whisper",       ConstraintTarget.Cells,  Ordered: false),
        new("between-line",  ConstraintTarget.Cells,  Ordered: false),

        // relations between two neighbouring cells
        new("kropki-black",  ConstraintTarget.Cells,  Ordered: false),
        new("kropki-white",  ConstraintTarget.Cells,  Ordered: false),
        new("xv-x",          ConstraintTarget.Cells,  Ordered: false),
        new("xv-v",          ConstraintTarget.Cells,  Ordered: false),
        new("inequality",    ConstraintTarget.Cells,  Ordered: true),

        // a property of one cell
        new("parity",        ConstraintTarget.Cells,  Ordered: false),

        // clues outside the grid
        new("sandwich",      ConstraintTarget.Anchor, Ordered: false),
        new("skyscraper",    ConstraintTarget.Anchor, Ordered: false),
        new("little-killer", ConstraintTarget.Anchor, Ordered: false),
    ];

    private static readonly Dictionary<string, ConstraintKind> _bySlug =
        _all.ToDictionary(k => k.Slug, StringComparer.Ordinal);

    #endregion
    #region Public properties and methods

    /// <summary>Every known kind.</summary>
    public static IReadOnlyList<ConstraintKind> All => _all;

    /// <summary>Whether the registry knows this slug.</summary>
    public static bool IsKnown(string slug) => _bySlug.ContainsKey(slug);

    /// <summary>The kind with this slug, or null when it is not known.</summary>
    public static ConstraintKind? Find(string slug) =>
        _bySlug.TryGetValue(slug, out var kind) ? kind : null;

    /// <summary>
    /// Whether the order of a constraint's cells is part of what it means. Unknown kinds answer
    /// true, so a kind the registry has not learned about yet is never merged with another puzzle
    /// on the strength of a guess.
    /// </summary>
    public static bool IsOrdered(string slug) =>
        !_bySlug.TryGetValue(slug, out var kind) || kind.Ordered;

    #endregion
}
