namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Two rows or columns are with 2 strong pairs with the same symbol each are
/// connected by a column / row that contains 2 of the candidates that are 
/// part of the strong pairs. These intersections must be in different blocks.
/// Then all candidates can be removed from the intersection of the blocks
/// of the remaining numbers of the strong pairs and the columns/rows 
/// through these candidates
/// https://www.ahr-sudoku.de/solving.php/technic/Skyscraper
/// </summary>
public class SkyScraperStrategy() : 
    StrategyBase("Skyscraper", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 130,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
        {
            // get all strong pairs in rows and columns
            var strongPairsCols = subSudoku.Cols
                .SelectMany(part => part.GetStrongPairs())
                .GroupBy(pair => pair.Symbol)
                .Where(pairs => pairs.Count() >= 2)
                .ToArray();
            foreach (var symbolGroup in strongPairsCols)
            {
                var symbol = symbolGroup.Key;
                foreach (var pairs in symbolGroup.Combinations(2))
                {
                    bool anyUpdate = false;
                    var connectedParts = (pairs[0].ConnectedPartitions(pairs[1], PartitionType.Row | PartitionType.Block)).ToArray();
                    if (connectedParts.Length == 1 && connectedParts[0].Type != PartitionType.Block)
                    {
                        var unconnectedCell1 = pairs[0].Cells.Where(c => !connectedParts[0].Contains(c)).First();
                        var unconnectedCell2 = pairs[1].Cells.Where(c => !connectedParts[0].Contains(c)).First();

                        var clearance1 = unconnectedCell1.Row(subSudoku)
                                            .Intersect(unconnectedCell2.Block(subSudoku))
                                            .Where(c => c.PencilMarks[symbol]);
                        var clearance2 = unconnectedCell2.Row(subSudoku)
                                            .Intersect(unconnectedCell1.Block(subSudoku))
                                            .Where(c => c.PencilMarks[symbol]);

                        int mark = updated.Count;

                        foreach (var cell in clearance1.Union(clearance2))
                        {
                            cell.PencilMarks.Clear(symbol);
                            updated.Add((cell, [symbol]));
                            anyUpdate = true;
                        }

                        if (anyUpdate)
                            ReportSkyscraper(symbol, pairs[0], pairs[1], connectedParts[0],
                                             unconnectedCell1, unconnectedCell2, updated, mark);
                    }
                    if (anyUpdate)
                        return;
                }
            }

            var strongPairsRows = subSudoku.Rows
                .SelectMany(part => part.GetStrongPairs())
                .GroupBy(pair => pair.Symbol)
                .Where(pairs => pairs.Count() >= 2)
                .ToArray();
            foreach (var symbolGroup in strongPairsRows)
            {
                var symbol = symbolGroup.Key;
                foreach (var pairs in symbolGroup.Combinations(2))
                {
                    bool anyUpdate = false;
                    var connectedParts = (pairs[0].ConnectedPartitions(pairs[1], PartitionType.Column | PartitionType.Block)).ToArray();
                    if (connectedParts.Length == 1 && connectedParts[0].Type != PartitionType.Block)
                    {
                        var unconnectedCell1 = pairs[0].Cells.Where(c => !connectedParts[0].Contains(c)).First();
                        var unconnectedCell2 = pairs[1].Cells.Where(c => !connectedParts[0].Contains(c)).First();

                        var clearance1 = unconnectedCell1.Col(subSudoku)
                                            .Intersect(unconnectedCell2.Block(subSudoku))
                                            .Where(c => c.PencilMarks[symbol]);
                        var clearance2 = unconnectedCell2.Col(subSudoku)
                                            .Intersect(unconnectedCell1.Block(subSudoku))
                                            .Where(c => c.PencilMarks[symbol]);

                        int mark = updated.Count;

                        foreach (var cell in clearance1.Union(clearance2))
                        {
                            cell.PencilMarks.Clear(symbol);
                            updated.Add((cell, [symbol]));
                            anyUpdate = true;
                        }

                        if (anyUpdate)
                            ReportSkyscraper(symbol, pairs[0], pairs[1], connectedParts[0],
                                             unconnectedCell1, unconnectedCell2, updated, mark);
                    }
                    if (anyUpdate)
                        return;
                }
            }
        }
    }

    /// <summary>
    /// Records one skyscraper. The two halves of the search find the same shape with rows and
    /// columns exchanged, so the annotation is built once here.
    /// </summary>
    private void ReportSkyscraper(Symbol symbol, SingleSymbolCellPair pair1, SingleSymbolCellPair pair2,
                                  Partition baseLine, Cell top1, Cell top2,
                                  List<CellSymbolGroup> updated, int mark)
    {
        if (Evidence is null)
            return;

        var foot1 = pair1.Cells.Single(c => c != top1);
        var foot2 = pair2.Cells.Single(c => c != top2);

        Report(new PatternInstance(this)
        {
            Cells =
            [
                new(foot1, EvidenceRole.Pattern, "base"),
                new(foot2, EvidenceRole.Pattern, "base"),
                new(top1, EvidenceRole.Pincer, "top"),
                new(top2, EvidenceRole.Pincer, "top"),
            ],
            Candidates =
            [
                new(foot1, symbol, EvidenceRole.SetA),
                new(top1, symbol, EvidenceRole.SetA),
                new(foot2, symbol, EvidenceRole.SetB),
                new(top2, symbol, EvidenceRole.SetB),
            ],
            Links =
            [
                new(foot1, top1, symbol, LinkKind.Strong),
                new(foot2, top2, symbol, LinkKind.Strong),
                new(foot1, foot2, symbol, LinkKind.Weak),
            ],
            Partitions =
            [
                .. pair1.Partition is null ? [] : new[] {
                    new PartitionNote(pair1.Partition, EvidenceRole.SetA, "strong link") },
                .. pair2.Partition is null ? [] : new[] {
                    new PartitionNote(pair2.Partition, EvidenceRole.SetB, "strong link") },
                new(baseLine, EvidenceRole.Witness, "holds both feet"),
            ],
            Eliminations = [.. updated.Skip(mark)],
            Note = $"Both feet lie on {baseLine.Name}, so they cannot both be {symbol.Value}. "
                 + $"One of the two tops therefore is.",
        });
    }
}
