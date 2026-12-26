namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Hidden unique rectangle. One corner holds nothing but the deadly symbol pair {a,b}. If in
/// the row and in the column of the diagonally opposite corner d the symbol b is a candidate
/// only in the two rectangle cells, then a can be removed from d:
///
/// d = a would push b into both neighbouring corners, which forces the bi-value corner to a
/// and completes the deadly pattern.
///
/// Unlike the other unique rectangle types this needs no corner with extra candidates - the
/// deduction is carried by the two hidden strong links.
///
/// Geometry-scoped through <see cref="DeadlyPattern.Rectangles"/>.
///
/// https://www.sudokuwiki.org/Hidden_Unique_Rectangles
/// </summary>
public class HiddenUniqueRectangleStrategy() :
     StrategyBase("Hidden unique rectangle", StrategyType.PencilMark,
                  SolverStrategyLevel.Advanced, 106, true, true)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
            foreach (var rect in DeadlyPattern.Rectangles(subSudoku))
                foreach (var corner in rect.Corners.Where(c => c.PencilMarks.CountSet == 2))
                {
                    // the two corners next to the diagonal one are the other end of the two
                    // strong links, and they always carry both symbols
                    Cell diagonal = rect.Opposite(corner);

                    foreach (var (locked, removable) in new[] { (rect.Symbols.Symbol1, rect.Symbols.Symbol2),
                                                                (rect.Symbols.Symbol2, rect.Symbols.Symbol1) })
                    {
                        if (!diagonal[removable])
                            continue;

                        // the symbol must be locked into the rectangle in both lines of the
                        // diagonal corner
                        if (diagonal.Row(subSudoku)[locked].Count() != 2 ||
                            diagonal.Col(subSudoku)[locked].Count() != 2)
                            continue;

                        // the diagonal corner is premise *and* target, so record before clearing
                        PatternInstance? evidence = null;
                        if (Evidence is not null)
                        {
                            var sides = rect.Corners.Except([corner, diagonal]).ToArray();
                            evidence = new PatternInstance(this)
                            {
                                Cells =
                                [
                                    new(corner, EvidenceRole.Pivot, "holds nothing but the pair"),
                                    .. sides.Select(c => new CellNote(c, EvidenceRole.Pattern)),
                                    new(diagonal, EvidenceRole.Pincer, "the opposite corner"),
                                ],
                                Candidates =
                                [
                                    .. rect.Corners.SelectMany(c => rect.Symbols.Symbols
                                        .Where(sym => c[sym])
                                        .Select(sym => new CandidateNote(c, sym, EvidenceRole.Pattern))),
                                    .. sides.Select(c => new CandidateNote(c, locked, EvidenceRole.SetA,
                                           "one end of a hidden strong link")),
                                    new(diagonal, locked, EvidenceRole.SetA, "the other end of both links"),
                                ],
                                Links =
                                [
                                    .. sides.Select(c => new CandidateLink(diagonal, c, locked, LinkKind.Strong)),
                                ],
                                Partitions =
                                [
                                    new(diagonal.Row(subSudoku), EvidenceRole.Witness,
                                        $"holds {locked.Value} only in the rectangle"),
                                    new(diagonal.Col(subSudoku), EvidenceRole.Witness,
                                        $"holds {locked.Value} only in the rectangle"),
                                ],
                                Note = $"If {diagonal.Name} were {removable.Value}, {locked.Value} would be "
                                     + $"forced into both neighbouring corners and {corner.Name} would take "
                                     + $"{removable.Value} - the deadly rectangle.",
                            };
                        }

                        int mark = updated.Count;
                        diagonal.PencilMarks.Clear(removable);
                        updated.Add((diagonal, [removable]));

                        if (evidence is not null)
                            Report(evidence, updated, mark);
                        return;
                    }
                }
    }
}
