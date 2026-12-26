namespace SudokuLib.Strategies.Explain;

/// <summary>
/// How two candidates in a chain are related.
/// </summary>
public enum LinkKind
{
    /// <summary>
    /// Exactly one of the two is true: they are the only two cells of a partition holding the
    /// symbol, or the only two candidates of a cell. Drawn solid.
    /// </summary>
    Strong,

    /// <summary>
    /// At most one of the two is true: they see each other. Drawn dashed.
    /// </summary>
    Weak,
}
