namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// Two strong pairs of the same Symbol, one in a column and one in a row
/// have one candidate each in a shared block. Then we can remove 
/// the candidate of the same symbol in the intersection of the row+column
/// throug the other candidate
/// https://www.ahr-sudoku.de/solving.php/technic/Two-String%20Kite
/// </summary>
public class TwoStringKiteStrategy() : 
    StrategyBase("2-string kite", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 151,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
        {
            // get all strong pairs in rows and columns
            SingleSymbolCellPair[] strongPairsRows = subSudoku.Rows.SelectMany(part => part.GetStrongPairs()).ToArray();
            SingleSymbolCellPair[] strongPairsCols = subSudoku.Cols.SelectMany(part => part.GetStrongPairs()).ToArray();

            // Consider those symbols that occur in both groups of strong pairs
            Symbol[] symbols = strongPairsRows.Select(p => p.Symbol)
                .Intersect(strongPairsCols.Select(p => p.Symbol))
                .Distinct()
                .ToArray();

            // build all possible pairs of strong pairs with the same symbol, one from the row group one from the column group
            foreach (Symbol symbol in symbols)
                foreach (SingleSymbolCellPair rowPair in strongPairsRows.Where(p => p.Symbol == symbol))
                    foreach (SingleSymbolCellPair colPair in strongPairsCols.Where(p => p.Symbol == symbol))
                    {
                        // the 4 cells must be distinct
                        if (!rowPair.Cells.Intersect(colPair.Cells).Any())
                        {
                            // which two of the four cells sit in the shared block used to be
                            // implicit in which branch fired; naming them makes the target one
                            // expression instead of four, and gives the technique its premise
                            Cell? linkA = null, linkB = null, farA = null, farB = null;

                            if (rowPair.Cell1.Partitions.Intersect(colPair.Cell1.Partitions).Any())
                                (linkA, linkB, farA, farB) = (rowPair.Cell1, colPair.Cell1, rowPair.Cell2, colPair.Cell2);
                            else if (rowPair.Cell1.Partitions.Intersect(colPair.Cell2.Partitions).Any())
                                (linkA, linkB, farA, farB) = (rowPair.Cell1, colPair.Cell2, rowPair.Cell2, colPair.Cell1);
                            else if (rowPair.Cell2.Partitions.Intersect(colPair.Cell1.Partitions).Any())
                                (linkA, linkB, farA, farB) = (rowPair.Cell2, colPair.Cell1, rowPair.Cell1, colPair.Cell2);
                            else if (rowPair.Cell2.Partitions.Intersect(colPair.Cell2.Partitions).Any())
                                (linkA, linkB, farA, farB) = (rowPair.Cell2, colPair.Cell2, rowPair.Cell1, colPair.Cell1);

                            if (linkA is null || linkB is null || farA is null || farB is null)
                                continue;

                            var targetCell = farA.Col(subSudoku).Intersect(farB.Row(subSudoku)).First();

                            // clear candidate from the target cell
                            int mark = updated.Count;
                            if (targetCell.PencilMarks.Clear(symbol))
                            {
                                updated.Add((targetCell, [symbol]));

                                Report(new PatternInstance(this)
                                {
                                    Cells =
                                    [
                                        new(linkA, EvidenceRole.Pattern, "in the shared block"),
                                        new(linkB, EvidenceRole.Pattern, "in the shared block"),
                                        new(farA, EvidenceRole.Pincer, "far end"),
                                        new(farB, EvidenceRole.Pincer, "far end"),
                                    ],
                                    Candidates =
                                    [
                                        new(linkA, symbol, EvidenceRole.SetA),
                                        new(farA, symbol, EvidenceRole.SetA),
                                        new(linkB, symbol, EvidenceRole.SetB),
                                        new(farB, symbol, EvidenceRole.SetB),
                                    ],
                                    Links =
                                    [
                                        new(linkA, farA, symbol, LinkKind.Strong),
                                        new(linkB, farB, symbol, LinkKind.Strong),
                                        new(linkA, linkB, symbol, LinkKind.Weak),
                                    ],
                                    Partitions =
                                    [
                                        .. rowPair.Partition is null ? [] : new[] {
                                            new PartitionNote(rowPair.Partition, EvidenceRole.SetA, "row link") },
                                        .. colPair.Partition is null ? [] : new[] {
                                            new PartitionNote(colPair.Partition, EvidenceRole.SetB, "column link") },
                                        new(linkA.Block(subSudoku), EvidenceRole.Witness, "joins the two links"),
                                    ],
                                    Eliminations = [.. updated.Skip(mark)],
                                    Note = $"{linkA.Name} and {linkB.Name} share a block, so they cannot "
                                         + $"both be {symbol.Value}. One of the far ends therefore is.",
                                });
                                return;
                            }
                        }
                    }
        }
    }
}
