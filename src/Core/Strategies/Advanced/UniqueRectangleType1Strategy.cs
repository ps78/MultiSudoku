namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// https://www.ahr-sudoku.de/solving.php/technic/Unique%20Rectangle%20Type%201
/// </summary>
public class UniqueRectangleType1Strategy() :
     StrategyBase("Unique rectangle type 1", StrategyType.PencilMark, 
                  SolverStrategyLevel.Advanced, 101, true, true)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
        {
            // group all naked pairs by their symbol-pair
            var nakedPairs = subSudoku.AllPartitions.SelectMany(p => p.GetNakedPairs()).GroupBy(pair => pair.SymbolPair);
            foreach (var group in nakedPairs)
            {
                var symbolPair = group.Key;

                // generate all combinations of 3 cells for a given symbol pair
                foreach (var nakedPairDuo in group.Combinations(2))
                {
                    Cell? commonCell = nakedPairDuo[0].Cells.Intersect(nakedPairDuo[1].Cells).FirstOrDefault();
                    // the two naked pairs must have one cell in common
                    if (commonCell != null)
                    {
                        // the three cells must be in 2 block partitions, 2 rows and 2 columns
                        var parts = nakedPairDuo[0].CellPair.Partitions.Union(nakedPairDuo[1].CellPair.Partitions).ToArray();
                        if (parts.Length == 6 && parts.Count(p => p.Type == PartitionType.Block) == 2)
                        {
                            Cell cell1 = nakedPairDuo[0].Cell1 == commonCell ? nakedPairDuo[0].Cell2 : nakedPairDuo[0].Cell1;
                            Cell cell2 = nakedPairDuo[1].Cell1 == commonCell ? nakedPairDuo[1].Cell2 : nakedPairDuo[1].Cell1;

                            Partition part1 = cell1.Row(subSudoku).Contains(commonCell) ? cell1.Col(subSudoku) : cell1.Row(subSudoku);
                            Partition part2 = cell2.Row(subSudoku).Contains(commonCell) ? cell2.Col(subSudoku) : cell2.Row(subSudoku);

                            Cell? cornerCell = part1.Intersect(part2).FirstOrDefault();

                            // swapping the two symbols along the diagonals must leave every
                            // partition unchanged - in a MultiSudoku the two blocks of this
                            // grid are not the whole story, see DeadlyPattern.IsDeadly
                            if (cornerCell != null &&
                                DeadlyPattern.IsDeadly(commonCell, cornerCell, cell1, cell2))
                            {
                                int mark = updated.Count;
                                var cleared = cornerCell.PencilMarks.Clear(symbolPair.Symbols);
                                if (cleared.Length > 0)
                                {
                                    updated.Add((cornerCell, cleared));

                                    Report(new PatternInstance(this)
                                    {
                                        Cells =
                                        [
                                            new(commonCell, EvidenceRole.Pattern, "floor"),
                                            new(cell1, EvidenceRole.Pattern, "floor"),
                                            new(cell2, EvidenceRole.Pattern, "floor"),
                                            new(cornerCell, EvidenceRole.Pincer, "the corner with more to offer"),
                                        ],
                                        Candidates =
                                        [
                                            .. new[] { commonCell, cell1, cell2 }.SelectMany(c =>
                                                symbolPair.Symbols.Select(s =>
                                                    new CandidateNote(c, s, EvidenceRole.Pattern))),
                                            // the pair is already gone from the corner, so what
                                            // is left there is exactly what it must take
                                            .. cornerCell.PencilMarks.GetMarksSet().Select(s =>
                                                new CandidateNote(cornerCell, s, EvidenceRole.Extra,
                                                    "one of these must be it")),
                                        ],
                                        Eliminations = [.. updated.Skip(mark)],
                                        Note = $"Three corners hold nothing but "
                                             + $"{symbolPair.Symbol1.Value} and {symbolPair.Symbol2.Value}. "
                                             + $"If {cornerCell.Name} took one of them too, the four cells "
                                             + $"could be swapped and the puzzle would have two solutions.",
                                    });
                                }
                            }
                        }
                    }
                }
            }
        }
    }
} 
