namespace SudokuLib.Data;

/// <summary>
/// Helpers for the flat value string that carries a puzzle's clues: one character per cell in
/// <c>Cell.Id</c> order, <c>0</c> for an empty cell.
/// </summary>
public static class ValueStrings
{
    #region Fields

    /// <summary>
    /// The character an empty cell is stored as. Matches <c>PuzzleMapper.BlankChar</c> and the
    /// bundled puzzle files.
    /// </summary>
    public const char Blank = '0';

    /// <summary>
    /// Characters the core reads as "no symbol", from <c>SymbolSet</c>'s default none characters.
    /// Note that a space is one of them, which is why normalising cannot simply strip whitespace.
    /// </summary>
    private const string _blankChars = " 0.";

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Puts a value string into the one form the store keeps: layout whitespace removed, every way
    /// of writing an empty cell written as <see cref="Blank"/>.
    /// <para>
    /// Line breaks and tabs are formatting and go; a space is <i>not</i> formatting, because
    /// <c>SymbolSet</c> reads it as an empty cell, so it becomes a <see cref="Blank"/> rather than
    /// disappearing. Stripping it — which is what reading the bundled files used to do — silently
    /// shortens a puzzle written with spaces for its blanks, and a value string of the wrong length
    /// is rejected by the core rather than quietly misread, but only after the damage is done.
    /// </para>
    /// </summary>
    public static string Normalise(string values)
    {
        var result = new System.Text.StringBuilder(values.Length);

        foreach (char c in values)
        {
            if (c is '\r' or '\n' or '\t')
                continue;

            result.Append(_blankChars.Contains(c) ? Blank : c);
        }

        return result.ToString();
    }

    /// <summary>
    /// Number of cells that carry a clue. Expects an already <see cref="Normalise">normalised</see>
    /// string.
    /// </summary>
    public static int CountGivens(string values) => values.Count(c => c != Blank);

    #endregion
}
