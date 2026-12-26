using System.Text;

namespace SudokuLib;

/// <summary>
/// A puzzle mid-solve: the values *and* the pencil marks, in cell-id order.
/// </summary>
/// <param name="Values">One character per cell, <c>0</c> for an empty cell — the same flat form
/// <see cref="MultiSudoku.AsString"/> produces and the API moves over the wire.</param>
/// <param name="Candidates">One entry per cell, holding that cell's remaining candidates as a
/// string of symbol characters; empty for a cell that holds a value.</param>
public readonly record struct PositionSnapshot(string Values, IReadOnlyList<string> Candidates)
{
    /// <summary>
    /// A snapshot of a puzzle that has only its clues in it, where the candidates are whatever the
    /// engine derives. Restoring one is the same as building the puzzle from the value string.
    /// </summary>
    public static PositionSnapshot Of(string values)
        => new(values, [.. Enumerable.Repeat(AllCandidates, values.Length)]);

    /// <summary>
    /// Marker for "whatever the engine derives", as opposed to a recorded set of candidates.
    /// <see cref="Position.Restore(MultiSudoku, string, IReadOnlyList{string})"/> leaves such a
    /// cell alone.
    /// </summary>
    public const string AllCandidates = "*";
}

/// <summary>
/// Captures and restores a position that has been reasoned about.
///
/// A puzzle string alone cannot express one. Only the three single-placing techniques leave the
/// pencil marks derivable from the values; everything past them eliminates candidates that no
/// amount of re-deriving will remove again, so a position reached by, say, a naked pair does not
/// round-trip through <see cref="MultiSudoku.AsString"/>. That is why the tests that need such a
/// position hand-edit <c>PencilMarks[x] = false</c> after construction.
///
/// <see cref="Sudoku.Assign(IEnumerable{string})"/> reads a format that does carry marks
/// (<c>"087|3|0142|..."</c>) but nothing writes it, and it is per-grid and row-oriented, which has
/// no MultiSudoku analogue. This pair works in cell-id order instead, which is the ordering the
/// engine, the stored puzzle files and the API's DTOs already agree on — so a snapshot maps onto
/// <c>PuzzleDto.Values</c> plus <c>CellStateDto.Candidates</c> with nothing in between.
/// </summary>
public static class Position
{
    /// <summary>
    /// Captures values and candidates. Cheap: no puzzle state is copied, only read.
    /// </summary>
    public static PositionSnapshot Snapshot(MultiSudoku sudoku)
    {
        var values = new StringBuilder(sudoku.Cells.Count);
        var candidates = new string[sudoku.Cells.Count];

        foreach (var cell in sudoku.Cells)
        {
            values.Append(cell.Empty ? '0' : cell.Value.Value);

            if (cell.Empty)
            {
                var marks = cell.PencilMarks.GetMarksSet();
                var chars = new char[marks.Length];
                for (int i = 0; i < marks.Length; i++)
                    chars[i] = marks[i].Value;
                candidates[cell.Id] = new string(chars);
            }
            else
            {
                candidates[cell.Id] = string.Empty;
            }
        }

        return new PositionSnapshot(values.ToString(), candidates);
    }

    /// <inheritdoc cref="Restore(MultiSudoku, string, IReadOnlyList{string})"/>
    public static void Restore(MultiSudoku sudoku, PositionSnapshot snapshot)
        => Restore(sudoku, snapshot.Values, snapshot.Candidates);

    /// <summary>
    /// Puts a snapshot onto a puzzle of the same geometry, whatever state that puzzle is in.
    ///
    /// Four passes, and the order of them is the whole of it. Values the snapshot does not want are
    /// cleared and the ones it does are set, because <see cref="Cell.Value"/>'s setter strips the
    /// symbol from every peer — marks written before the values would simply be undone. The marks
    /// are then reset, which re-derives them from the values alone and so erases whatever had been
    /// eliminated on the way here. Only then are the recorded candidates applied, with
    /// <see cref="PencilMarks.ClearAllBut"/>: a snapshot has at most what the engine derives and
    /// never more, so narrowing is all that is ever needed.
    ///
    /// Without the reset this would silently keep eliminations the snapshot does not have, which
    /// is exactly the bug that makes a mined example unreproducible.
    /// </summary>
    /// <exception cref="ArgumentException">The snapshot does not fit the puzzle.</exception>
    public static void Restore(MultiSudoku sudoku, string values, IReadOnlyList<string> candidates)
    {
        if (values.Length != sudoku.Cells.Count)
            throw new ArgumentException(
                $"Snapshot has {values.Length} values but the puzzle has {sudoku.Cells.Count} cells");

        if (candidates.Count != sudoku.Cells.Count)
            throw new ArgumentException(
                $"Snapshot has {candidates.Count} candidate entries but the puzzle has {sudoku.Cells.Count} cells");

        foreach (var cell in sudoku.Cells)
        {
            var symbol = sudoku.Symbols[values[cell.Id]];
            if (cell.Value != symbol)
                cell.Value = symbol;
        }

        foreach (var grid in sudoku)
            grid.ResetAllPencilMarks();

        foreach (var cell in sudoku.Cells)
        {
            if (!cell.Empty)
                continue;

            var recorded = candidates[cell.Id];
            if (recorded == PositionSnapshot.AllCandidates)
                continue;

            var keep = new Symbol[recorded.Length];
            for (int i = 0; i < recorded.Length; i++)
                keep[i] = sudoku.Symbols[recorded[i]];

            cell.PencilMarks.ClearAllBut(keep);
        }
    }
}
