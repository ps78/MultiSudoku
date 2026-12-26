namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Unique rectangle type 5. Every corner carrying extra candidates carries the same single
/// extra candidate c, and the remaining corners hold nothing but the deadly symbol pair. One
/// of those corners must take c, otherwise the four cells form the deadly pattern, so c can
/// be removed from every cell that sees all of them.
///
/// This is the generalisation of type 2 to two diagonal corners or three corners; the two
/// adjacent corners case is left to <see cref="UniqueRectangleType2Strategy"/>, which runs
/// first.
///
/// Geometry-scoped through <see cref="DeadlyPattern.Rectangles"/>.
///
/// https://www.sudokuwiki.org/Unique_Rectangles
/// </summary>
public class UniqueRectangleType5Strategy() :
     StrategyBase("Unique rectangle type 5", StrategyType.PencilMark,
                  SolverStrategyLevel.Advanced, 103, true, true)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
            foreach (var rect in DeadlyPattern.Rectangles(subSudoku))
            {
                // two corners or more with extras, and one extra apiece: counted before listed
                var (withExtras, most) = rect.Extras();
                if (withExtras < 2 || most != 1)
                    continue;

                var extraCorners = rect.Corners.Where(c => rect.ExtraSymbols(c).Length > 0).ToArray();
                if (extraCorners.Length < 2)
                    continue;

                // all of them must carry the same single extra candidate
                var extras = extraCorners.SelectMany(rect.ExtraSymbols).Distinct().ToArray();
                if (extras.Length != 1 || extraCorners.Any(c => rect.ExtraSymbols(c).Length != 1))
                    continue;

                Symbol extra = extras[0];
                var targets = extraCorners.CommonPeers(extra);

                int mark = updated.Count;

                foreach (var cell in targets)
                {
                    cell.PencilMarks.Clear(extra);
                    updated.Add((cell, [extra]));
                }

                if (targets.Length > 0)
                {
                    var floor = rect.Corners.Except(extraCorners).ToArray();

                    Report(new PatternInstance(this)
                    {
                        Cells =
                        [
                            .. floor.Select(c => new CellNote(c, EvidenceRole.Pattern, "floor")),
                            .. extraCorners.Select(c => new CellNote(c, EvidenceRole.SetB, "carries the extra")),
                        ],
                        Candidates =
                        [
                            .. rect.Corners.SelectMany(c => rect.Symbols.Symbols.Select(sym =>
                                new CandidateNote(c, sym, EvidenceRole.Pattern))),
                            .. extraCorners.Select(c => new CandidateNote(c, extra, EvidenceRole.Extra)),
                        ],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"One of the corners carrying {extra.Value} must take it, or the four "
                             + $"cells hold nothing but {rect.Symbols.Symbol1.Value} and "
                             + $"{rect.Symbols.Symbol2.Value} and the puzzle has two solutions.",
                    });
                    return;
                }
            }
    }
}
