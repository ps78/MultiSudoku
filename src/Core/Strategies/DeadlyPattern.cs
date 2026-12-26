namespace SudokuLib.Strategies;

/// <summary>
/// Shared frame finder for the unique rectangle strategies.
///
/// A proper Sudoku has exactly one solution, so no solution may contain four cells on two
/// rows, two columns and exactly two blocks holding only two symbols in a diagonal pattern -
/// swapping them would give a second solution. Every unique rectangle technique starts from
/// such a frame and derives what must be true to avoid it.
/// </summary>
public static class DeadlyPattern
{
    /// <summary>
    /// The four corners of a potential deadly pattern together with the symbol pair that
    /// would make it deadly. All four corners are empty and still have both symbols as
    /// candidates, and they cover exactly two blocks.
    /// </summary>
    public readonly struct Rectangle(SymbolPair symbols, Cell topLeft, Cell topRight,
                                     Cell bottomLeft, Cell bottomRight)
    {
        public readonly SymbolPair Symbols = symbols;

        /// <summary>
        /// The corners in reading order: top-left, top-right, bottom-left, bottom-right.
        /// </summary>
        public readonly Cell[] Corners = [topLeft, topRight, bottomLeft, bottomRight];

        /// <summary>
        /// The corner diagonally opposite to the given one
        /// </summary>
        public Cell Opposite(Cell corner) => Corners[3 - Array.IndexOf(Corners, corner)];

        /// <summary>
        /// The corner sharing a row with the given one
        /// </summary>
        public Cell InSameRow(Cell corner) => Corners[Array.IndexOf(Corners, corner) ^ 1];

        /// <summary>
        /// The corner sharing a column with the given one
        /// </summary>
        public Cell InSameCol(Cell corner) => Corners[Array.IndexOf(Corners, corner) ^ 2];

        /// <summary>
        /// The candidates of a corner that are not part of the deadly symbol pair
        /// </summary>
        public Symbol[] ExtraSymbols(Cell corner)
        {
            var pair = Symbols;
            return [.. corner.PencilMarks.GetMarksSet().Where(s => !pair.Contains(s))];
        }

        /// <summary>
        /// How many extra candidates a corner has: the length of <see cref="ExtraSymbols"/>
        /// without building it. Every corner still has both symbols of the pair — that is what
        /// <see cref="Rectangles"/> yields — so the rest of its candidates are the extras.
        /// </summary>
        public int ExtraCount(Cell corner) => corner.PencilMarks.CountSet - 2;

        /// <summary>
        /// How many corners have extra candidates, and the most any one of them has. What every
        /// unique rectangle type asks first, and most frames fail.
        /// </summary>
        public (int Corners, int Most) Extras()
        {
            int corners = 0, most = 0;
            foreach (var corner in Corners)
            {
                int extras = ExtraCount(corner);
                if (extras > 0)
                    corners++;
                most = Math.Max(most, extras);
            }
            return (corners, most);
        }

        public override string ToString()
            => $"{Symbols} in {string.Join(',', Corners.Select(c => c.Name))}";
    }

    /// <summary>
    /// True if exchanging the two symbols between the two diagonals of a rectangle would leave
    /// every partition holding the same symbols. That is what makes the pattern deadly: the
    /// swapped grid is a second, equally valid solution.
    ///
    /// In a standard grid this is the familiar "the four corners must cover exactly two blocks"
    /// rule, plus the case where a block is large enough to hold all four. In a MultiSudoku a
    /// corner can also sit in a shared block and therefore in the rows and columns of a second
    /// grid, and the swap has to balance in those as well - checking only the blocks of one grid
    /// admits rectangles whose swap breaks the neighbouring grid.
    /// </summary>
    public static bool IsDeadly(Cell firstDiagonalStart, Cell firstDiagonalEnd,
                                Cell secondDiagonalStart, Cell secondDiagonalEnd)
    {
        // every partition of every corner; one met twice is simply checked twice
        foreach (var corner in (ReadOnlySpan<Cell>)[firstDiagonalStart, firstDiagonalEnd,
                                                    secondDiagonalStart, secondDiagonalEnd])
            foreach (var p in corner.Partitions)
            {
                int first = (p.Contains(firstDiagonalStart) ? 1 : 0) + (p.Contains(firstDiagonalEnd) ? 1 : 0);
                int second = (p.Contains(secondDiagonalStart) ? 1 : 0) + (p.Contains(secondDiagonalEnd) ? 1 : 0);
                if (first != second)
                    return false;
            }

        return true;
    }

    /// <summary>
    /// Enumerates every potential deadly pattern of a grid.
    ///
    /// Geometry-scoped: a rectangle is defined by two rows and two columns of one grid, so
    /// the search runs per grid. A shared block of a MultiSudoku is still handled correctly,
    /// because the block count is taken relative to the grid being searched.
    /// </summary>
    /// <remarks>
    /// There are a few thousand frames in a grid and a unique rectangle technique walks all of them
    /// on every position, so they are rejected cheapest first: a filled corner, then fewer than two
    /// candidates common to all four corners — which yields nothing whether or not the frame is
    /// deadly — and only then the deadly test, which walks every partition of every corner.
    /// </remarks>
    public static IEnumerable<Rectangle> Rectangles(Sudoku sudoku)
    {
        for (int row1 = 0; row1 < sudoku.Size - 1; row1++)
            for (int row2 = row1 + 1; row2 < sudoku.Size; row2++)
                for (int col1 = 0; col1 < sudoku.Size - 1; col1++)
                {
                    var topLeft = sudoku.Cell(row1, col1);
                    var bottomLeft = sudoku.Cell(row2, col1);
                    if (!topLeft.Empty || !bottomLeft.Empty)
                        continue;

                    for (int col2 = col1 + 1; col2 < sudoku.Size; col2++)
                    {
                        Cell[] corners = [topLeft, sudoku.Cell(row1, col2), bottomLeft, sudoku.Cell(row2, col2)];

                        if (!corners[1].Empty || !corners[3].Empty)
                            continue;

                        var shared = SharedCandidates(corners);
                        if (shared.Length < 2)
                            continue;

                        if (!IsDeadly(corners[0], corners[3], corners[1], corners[2]))
                            continue;

                        foreach (var comb in shared.Combinations(2))
                            yield return new Rectangle(new SymbolPair(comb[0], comb[1]),
                                                       corners[0], corners[1], corners[2], corners[3]);
                    }
                }
    }

    /// <summary>
    /// The candidates every corner still has, in symbol order.
    /// </summary>
    private static Symbol[] SharedCandidates(Cell[] corners)
    {
        var first = corners[0].PencilMarks;
        if (first.CountSet < 2)
            return [];

        var marks0 = first.Marks;
        var marks1 = corners[1].PencilMarks.Marks;
        var marks2 = corners[2].PencilMarks.Marks;
        var marks3 = corners[3].PencilMarks.Marks;

        int count = 0;
        for (int i = 1; i < marks0.Length; i++)
            if (marks0[i] && marks1[i] && marks2[i] && marks3[i])
                count++;

        if (count < 2)
            return [];

        var shared = new Symbol[count];
        int next = 0;
        for (int i = 1; i < marks0.Length; i++)
            if (marks0[i] && marks1[i] && marks2[i] && marks3[i])
                shared[next++] = corners[0].Symbols[i];

        return shared;
    }
}
