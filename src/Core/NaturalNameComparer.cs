namespace SudokuLib;

/// <summary>
/// Compares names so that embedded runs of digits are ordered by their numeric value
/// instead of character by character, i.e. "Row 2" sorts before "Row 10".
///
/// This is used to assign the ids of cells, partitions and Sudokus (see
/// Extensions.GenerateIds). A plain string comparison happens to be correct for Sudokus
/// with up to 9 rows/columns, but scrambles the order as soon as any coordinate reaches
/// two digits, which would make the cell order of a MultiSudoku differ from the
/// row-by-row order of the individual Sudokus.
/// </summary>
public sealed class NaturalNameComparer : IComparer<string>
{
    /// <summary>
    /// Shared instance. The comparer is stateless
    /// </summary>
    public static readonly NaturalNameComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            // two digit runs are compared by numeric value
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                int startX = i, startY = j;
                while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                while (j < y.Length && char.IsAsciiDigit(y[j])) j++;

                // leading zeros carry no value, so they must not influence the comparison
                var digitsX = x.AsSpan(startX, i - startX).TrimStart('0');
                var digitsY = y.AsSpan(startY, j - startY).TrimStart('0');

                // the longer run of significant digits is the larger number
                if (digitsX.Length != digitsY.Length)
                    return digitsX.Length - digitsY.Length;

                int digitCompare = digitsX.SequenceCompareTo(digitsY);
                if (digitCompare != 0)
                    return digitCompare;
            }
            // anything else is compared character by character
            else
            {
                int charCompare = x[i].CompareTo(y[j]);
                if (charCompare != 0)
                    return charCompare;
                i++;
                j++;
            }
        }

        // all compared parts are equal, so the shorter remainder sorts first
        return (x.Length - i) - (y.Length - j);
    }
}
