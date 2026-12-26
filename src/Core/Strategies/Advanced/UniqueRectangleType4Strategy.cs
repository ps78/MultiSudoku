namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Unique rectangle type 4. Two corners of the rectangle hold nothing but the deadly symbol
/// pair, the other two hold it plus extra candidates. If in a partition shared by the two
/// roof cells one symbol of the pair - say b - is a candidate only in those two cells, then
/// the other symbol a can be removed from both of them:
///
/// assuming a roof cell were a forces b into the other roof cell, and each floor cell then
/// takes the symbol its own column-mate did not, which is exactly the deadly pattern.
///
/// Geometry-scoped through <see cref="DeadlyPattern.Rectangles"/>.
///
/// https://www.sudokuwiki.org/Unique_Rectangles
/// </summary>
public class UniqueRectangleType4Strategy() :
     StrategyBase("Unique rectangle type 4", StrategyType.PencilMark,
                  SolverStrategyLevel.Advanced, 105, true, true)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
            foreach (var rect in DeadlyPattern.Rectangles(subSudoku))
            {
                // two corners with extras, counted before listed
                if (rect.Extras().Corners != 2)
                    continue;

                var roof = rect.Corners.Where(c => rect.ExtraSymbols(c).Length > 0).ToArray();
                if (roof.Length != 2)
                    continue;

                // the two roof cells must share a partition for one symbol to be locked in them
                foreach (var part in roof[0].Partitions.Intersect(roof[1].Partitions))
                    foreach (var (locked, removable) in new[] { (rect.Symbols.Symbol1, rect.Symbols.Symbol2),
                                                                (rect.Symbols.Symbol2, rect.Symbols.Symbol1) })
                    {
                        if (part[locked].Count() != 2)
                            continue;

                        // the roof cells are premise *and* target, so what they hold has to be
                        // recorded before the elimination takes it away
                        PatternInstance? evidence = null;
                        if (Evidence is not null)
                        {
                            var floor = rect.Corners.Except(roof).ToArray();
                            evidence = new PatternInstance(this)
                            {
                                Cells =
                                [
                                    .. floor.Select(c => new CellNote(c, EvidenceRole.Pattern, "floor")),
                                    .. roof.Select(c => new CellNote(c, EvidenceRole.SetB, "roof")),
                                ],
                                Candidates =
                                [
                                    .. rect.Corners.SelectMany(c => rect.Symbols.Symbols.Select(sym =>
                                        new CandidateNote(c, sym, EvidenceRole.Pattern))),
                                    .. roof.Select(c => new CandidateNote(c, locked, EvidenceRole.Pivot,
                                           "locked into the roof")),
                                    .. roof.SelectMany(c => rect.ExtraSymbols(c).Select(sym =>
                                        new CandidateNote(c, sym, EvidenceRole.Extra))),
                                ],
                                Partitions = [new(part, EvidenceRole.Witness,
                                    $"holds {locked.Value} only in the roof")],
                                Note = $"{locked.Value} can only go in the roof, so a roof cell taking "
                                     + $"{removable.Value} would complete the deadly rectangle.",
                            };
                        }

                        bool anyUpdate = false;
                        int mark = updated.Count;

                        foreach (var cell in roof)
                            if (cell.PencilMarks.Clear(removable))
                            {
                                updated.Add((cell, [removable]));
                                anyUpdate = true;
                            }

                        if (anyUpdate)
                        {
                            if (evidence is not null)
                                Report(evidence, updated, mark);
                            return;
                        }
                    }
            }
    }
}
