namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Unique rectangle type 3. Two corners of the rectangle hold nothing but the deadly symbol
/// pair, the other two hold it plus a set E of extra candidates. To avoid the deadly pattern
/// at least one of the two roof cells must take one of E, so the roof behaves like a single
/// virtual cell with the candidates E.
///
/// In a partition shared by both roof cells this virtual cell can complete a naked subset
/// with |E|-1 further cells; the symbols of that subset are then removed from the rest of the
/// partition.
///
/// Geometry-scoped through <see cref="DeadlyPattern.Rectangles"/>.
///
/// https://www.sudokuwiki.org/Unique_Rectangles
/// </summary>
public class UniqueRectangleType3Strategy() :
     StrategyBase("Unique rectangle type 3", StrategyType.PencilMark,
                  SolverStrategyLevel.Advanced, 104, true, true)
{
    /// <summary>
    /// Largest naked subset the roof cell is allowed to take part in
    /// </summary>
    public int MaxSubsetSize { get; set; } = 4;

    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
            foreach (var rect in DeadlyPattern.Rectangles(subSudoku))
            {
                // exactly two corners must be reduced to the deadly pair, counted before listed
                if (rect.Extras().Corners != 2)
                    continue;

                var roof = rect.Corners.Where(c => rect.ExtraSymbols(c).Length > 0).ToArray();
                if (roof.Length != 2)
                    continue;

                var extras = roof.SelectMany(rect.ExtraSymbols).Distinct().ToArray();
                if (extras.Length < 2 || extras.Length > MaxSubsetSize)
                    continue;

                foreach (var part in roof[0].Partitions.Intersect(roof[1].Partitions))
                {
                    var others = part.EmptyCells.Where(c => c != roof[0] && c != roof[1]).ToArray();

                    foreach (var subset in others.Combinations(extras.Length - 1))
                    {
                        var symbols = subset.SelectMany(c => c.PencilMarks.GetMarksSet())
                                            .Union(extras)
                                            .ToArray();

                        // the virtual cell plus the subset must be locked on |E| symbols
                        if (symbols.Length != extras.Length)
                            continue;

                        bool anyUpdate = false;
                        int mark = updated.Count;

                        foreach (var cell in others.Except(subset))
                        {
                            var cleared = cell.PencilMarks.Clear(symbols);
                            if (cleared.Length > 0)
                            {
                                updated.Add((cell, cleared));
                                anyUpdate = true;
                            }
                        }

                        if (anyUpdate)
                        {
                            var floor = rect.Corners.Except(roof).ToArray();

                            Report(new PatternInstance(this)
                            {
                                Cells =
                                [
                                    .. floor.Select(c => new CellNote(c, EvidenceRole.Pattern, "floor")),
                                    .. roof.Select(c => new CellNote(c, EvidenceRole.SetB,
                                           "roof, acting as one virtual cell")),
                                    .. subset.Select(c => new CellNote(c, EvidenceRole.SetA,
                                           "completes the naked subset")),
                                ],
                                Candidates =
                                [
                                    .. rect.Corners.SelectMany(c => rect.Symbols.Symbols.Select(sym =>
                                        new CandidateNote(c, sym, EvidenceRole.Pattern))),
                                    .. roof.SelectMany(c => rect.ExtraSymbols(c).Select(sym =>
                                        new CandidateNote(c, sym, EvidenceRole.Extra))),
                                    .. subset.SelectMany(c => c.PencilMarks.GetMarksSet().Select(sym =>
                                        new CandidateNote(c, sym, EvidenceRole.SetA))),
                                ],
                                Partitions = [new(part, EvidenceRole.Witness, "holds the subset")],
                                Eliminations = [.. updated.Skip(mark)],
                                Note = $"The roof must take one of "
                                     + $"{string.Join(", ", extras.Select(sym => sym.Value))}, so it acts "
                                     + $"as one more cell and completes a naked subset in {part.Name}.",
                            });
                            return;
                        }
                    }
                }
            }
    }
}
