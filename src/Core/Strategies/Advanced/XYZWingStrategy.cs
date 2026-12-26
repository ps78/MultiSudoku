namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// XYZ-Wing. A pivot cell with the three candidates {x,y,z} sees two bi-value pincer
/// cells {x,z} and {y,z}. The pivot is x, y or z; in the first two cases the matching
/// pincer is forced to z, so one of the three cells holds z. z can therefore be removed
/// from every cell that sees all three - which, unlike the XY-Wing, includes the pivot.
///
/// Partition-scoped: works across the overlapping grids of a MultiSudoku.
///
/// https://www.sudokuwiki.org/XYZ_Wing
/// </summary>
public class XYZWingStrategy() :
    StrategyBase("XYZ-Wing", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 180,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        var biValueCells = sudoku.Cells.Where(c => c.PencilMarks.CountSet == 2).ToArray();

        foreach (var pivot in sudoku.Cells.Where(c => c.PencilMarks.CountSet == 3))
        {
            // both pincers must be subsets of the pivot's candidates
            var pincers = biValueCells
                .Where(c => c.Sees(pivot) && c.PencilMarks.GetMarksSet().All(s => pivot[s]))
                .ToArray();

            foreach (var comb in pincers.Combinations(2))
            {
                var shared = comb[0].PencilMarks.GetMarksSet()
                                    .Intersect(comb[1].PencilMarks.GetMarksSet())
                                    .ToArray();

                // the two pincers together must cover all three pivot candidates and
                // overlap in exactly the one that can be eliminated
                if (shared.Length != 1)
                    continue;

                Symbol z = shared[0];
                var targets = new[] { pivot, comb[0], comb[1] }.CommonPeers(z);

                int mark = updated.Count;

                foreach (var cell in targets)
                {
                    cell.PencilMarks.Clear(z);
                    updated.Add((cell, [z]));
                }

                if (targets.Length > 0)
                {
                    Report(new PatternInstance(this)
                    {
                        Cells =
                        [
                            new(pivot, EvidenceRole.Pivot),
                            new(comb[0], EvidenceRole.Pincer),
                            new(comb[1], EvidenceRole.Pincer),
                        ],
                        Candidates =
                        [
                            .. pivot.PencilMarks.GetMarksSet().Where(s => s != z).Select(s =>
                                new CandidateNote(pivot, s, EvidenceRole.Pattern)),
                            .. comb.SelectMany(c => c.PencilMarks.GetMarksSet().Where(s => s != z)
                                .Select(s => new CandidateNote(c, s, EvidenceRole.Pattern))),
                            new(pivot, z, EvidenceRole.Extra, "the pivot can be it too"),
                            new(comb[0], z, EvidenceRole.Extra),
                            new(comb[1], z, EvidenceRole.Extra),
                        ],
                        Links =
                        [
                            new(pivot, z, comb[0], z, LinkKind.Weak),
                            new(pivot, z, comb[1], z, LinkKind.Weak),
                        ],
                        Eliminations = [.. updated.Skip(mark)],
                        Note = $"One of these three cells holds {z.Value}, so nothing seeing all three "
                             + $"can be it.",
                    });
                    return;
                }
            }
        }
    }
}
