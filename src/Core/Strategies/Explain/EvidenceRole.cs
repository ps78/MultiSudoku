namespace SudokuLib.Strategies.Explain;

/// <summary>
/// The part an annotated cell, candidate or partition plays in a technique's argument.
///
/// One vocabulary serves all techniques on purpose: a reader who learns the ten roles once can
/// read every diagram in the catalogue. That is why the two base and cover lines of a fish, the
/// two colour classes of simple colouring, the two almost locked sets of an ALS-XZ and the floor
/// and roof of a unique rectangle all share <see cref="SetA"/> and <see cref="SetB"/> — they are
/// the same idea, "the two sides of a two-sided argument", and giving each family its own pair of
/// colours would defeat the point. The wording specific to a family goes in the annotation's note
/// ("base row 3", "roof"), not into a new role.
/// </summary>
public enum EvidenceRole
{
    /// <summary>No particular role. Only used as a default.</summary>
    None = 0,

    /// <summary>
    /// A cell or candidate that constitutes the pattern, where the pattern has no two sides:
    /// the cells of a naked subset, the vertices of a fish, the nodes of a chain, the floor of a
    /// unique rectangle.
    /// </summary>
    Pattern,

    /// <summary>One of the two sides of a two-sided argument. See the type comment.</summary>
    SetA,

    /// <summary>The other side. See the type comment.</summary>
    SetB,

    /// <summary>The cell an argument turns on: the pivot of a wing, the hinge of an empty rectangle.</summary>
    Pivot,

    /// <summary>
    /// A cell that does the eliminating together with another one: the two pincers of a wing, the
    /// two ends of a pair of strong links, the endpoints of a chain.
    /// </summary>
    Pincer,

    /// <summary>
    /// A candidate that breaks the pattern and on which the deduction nevertheless turns — the fin
    /// of a finned fish. Drawing it like a pattern cell would be a lie about what it is.
    /// </summary>
    Fin,

    /// <summary>
    /// A candidate the pattern carries over and above its defining ones: the extras on a unique
    /// rectangle's roof, the third candidate of an XYZ pivot, the non-common symbols of an ALS.
    /// </summary>
    Extra,

    /// <summary>A candidate the technique removes.</summary>
    Target,

    /// <summary>A value the technique places.</summary>
    Placed,

    /// <summary>
    /// Supporting evidence rather than part of the pattern — most often an absence claim, which is
    /// why partitions are annotated and not only cells: "the symbol appears nowhere else in this
    /// house", "every candidate of this block lies on these two lines".
    /// </summary>
    Witness,
}
