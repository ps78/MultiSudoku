namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// A strong pair in a row/column and a strong pair in a block 
/// are connected by a column/row that contains one cell of each pair
/// Then the candidate of the same symbol can be removed in the inter-
/// section of the row+column through the other cells of the 
/// strong pairs
/// https://www.ahr-sudoku.de/solving.php/technic/Turbot%20Fish
/// </summary>
public class TurbotFishStrategy() : 
    StrategyBase("Turbot fish", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 120,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
        {
            // get all strong pairs in rows and columns and blocks
            var strongPairsRows = subSudoku.Rows.SelectMany(part => part.GetStrongPairs()).ToArray();
            var strongPairsCols = subSudoku.Cols.SelectMany(part => part.GetStrongPairs()).ToArray();
            var strongPairsBlocks = subSudoku.Blocks.SelectMany(part => part.GetStrongPairs()).ToArray();

            // Get the symbols occurring in strong pairs
            var rowSymbols = strongPairsRows.Select(p => p.Symbol).Distinct().ToArray();
            var colSymbols = strongPairsCols.Select(p => p.Symbol).Distinct().ToArray();
            var blockSymbols = strongPairsBlocks.Select(p => p.Symbol).Distinct().ToArray();

            foreach (var symbol in rowSymbols)
            {
                // look for a strong pair in a row and a block where one element each is connected by a column
                foreach (var rowPair in strongPairsRows.Where(p => p.Symbol == symbol))
                    foreach (var blockPair in strongPairsBlocks.Where(p => p.Symbol == symbol))
                    {
                        if (!rowPair.Cells.Intersect(blockPair.Cells).Any()) // the pairs must be distinct
                        {
                            Cell? endCell1 = null, endCell2 = null;

                            if (rowPair.Cell1.Col(subSudoku) == blockPair.Cell1.Col(subSudoku))
                                (endCell1, endCell2) = (rowPair.Cell2, blockPair.Cell2);
                            else if (rowPair.Cell1.Col(subSudoku) == blockPair.Cell2.Col(subSudoku))
                                (endCell1, endCell2) = (rowPair.Cell2, blockPair.Cell1);
                            else if (rowPair.Cell2.Col(subSudoku) == blockPair.Cell1.Col(subSudoku))
                                (endCell1, endCell2) = (rowPair.Cell1, blockPair.Cell2);
                            else if (rowPair.Cell2.Col(subSudoku) == blockPair.Cell2.Col(subSudoku))
                                (endCell1, endCell2) = (rowPair.Cell1, blockPair.Cell1);

                            if (endCell1 != null && endCell2 != null)
                            {
                                var isecCell = endCell1.Col(subSudoku).Intersect(endCell2.Row(subSudoku)).First();
                                if (!rowPair.Cells.Concat(blockPair.Cells).Contains(isecCell))
                                {
                                    int mark = updated.Count;
                                    if (isecCell.PencilMarks.Clear(symbol))
                                    {
                                        updated.Add((isecCell, [symbol]));

                                        // the joined ends are whichever cells of the two links are
                                        // not the far ends; the branch above chose them implicitly
                                        var link1 = rowPair.Cells.Single(c => c != endCell1);
                                        var link2 = blockPair.Cells.Single(c => c != endCell2);

                                        ReportTurbot(symbol, rowPair, blockPair, link1, link2,
                                                     endCell1, endCell2, link1.Col(subSudoku),
                                                     updated, mark);
                                        return;
                                    }
                                }
                            }
                        }
                    }

                // look for a strong pair in a column and a block where one element each is connected by a row
                foreach (var colPair in strongPairsCols.Where(p => p.Symbol == symbol))
                    foreach (var blockPair in strongPairsBlocks.Where(p => p.Symbol == symbol))
                    {
                        if (!colPair.Cells.Intersect(blockPair.Cells).Any()) // the pairs must be distinct
                        {
                            Cell? endCell1 = null, endCell2 = null;

                            if (colPair.Cell1.Row(subSudoku) == blockPair.Cell1.Row(subSudoku))
                                (endCell1, endCell2) = (colPair.Cell2, blockPair.Cell2);
                            else if (colPair.Cell1.Row(subSudoku) == blockPair.Cell2.Row(subSudoku))
                                (endCell1, endCell2) = (colPair.Cell2, blockPair.Cell1);
                            else if (colPair.Cell2.Row(subSudoku) == blockPair.Cell1.Row(subSudoku))
                                (endCell1, endCell2) = (colPair.Cell1, blockPair.Cell2);
                            else if (colPair.Cell2.Row(subSudoku) == blockPair.Cell2.Row(subSudoku))
                                (endCell1, endCell2) = (colPair.Cell1, blockPair.Cell1);

                            if (endCell1 != null && endCell2 != null)
                            {
                                var isecCell = endCell1.Row(subSudoku)
                                                .Intersect(endCell2.Col(subSudoku)).First();
                                if (!colPair.Cells.Concat(blockPair.Cells).Contains(isecCell))
                                {
                                    int mark = updated.Count;
                                    if (isecCell.PencilMarks.Clear(symbol))
                                    {
                                        updated.Add((isecCell, [symbol]));

                                        var link1 = colPair.Cells.Single(c => c != endCell1);
                                        var link2 = blockPair.Cells.Single(c => c != endCell2);

                                        ReportTurbot(symbol, colPair, blockPair, link1, link2,
                                                     endCell1, endCell2, link1.Row(subSudoku),
                                                     updated, mark);
                                        return;
                                    }
                                }
                            }
                        }
                    }
            }
        }
    }

    /// <summary>
    /// Records one turbot fish. Both halves of the search find the same shape - two strong links
    /// on one symbol joined by a third house - and differ only in which houses play which part, so
    /// the annotation is built once here rather than twice inline.
    /// </summary>
    private void ReportTurbot(Symbol symbol, SingleSymbolCellPair pairA, SingleSymbolCellPair pairB,
                              Cell link1, Cell link2, Cell far1, Cell far2, Partition joining,
                              List<CellSymbolGroup> updated, int mark)
    {
        if (Evidence is null)
            return;

        Report(new PatternInstance(this)
        {
            Cells =
            [
                new(link1, EvidenceRole.Pattern, "joined end"),
                new(link2, EvidenceRole.Pattern, "joined end"),
                new(far1, EvidenceRole.Pincer, "far end"),
                new(far2, EvidenceRole.Pincer, "far end"),
            ],
            Candidates =
            [
                new(link1, symbol, EvidenceRole.SetA),
                new(far1, symbol, EvidenceRole.SetA),
                new(link2, symbol, EvidenceRole.SetB),
                new(far2, symbol, EvidenceRole.SetB),
            ],
            Links =
            [
                new(link1, far1, symbol, LinkKind.Strong),
                new(link2, far2, symbol, LinkKind.Strong),
                new(link1, link2, symbol, LinkKind.Weak),
            ],
            Partitions =
            [
                .. pairA.Partition is null ? [] : new[] {
                    new PartitionNote(pairA.Partition, EvidenceRole.SetA, "strong link") },
                .. pairB.Partition is null ? [] : new[] {
                    new PartitionNote(pairB.Partition, EvidenceRole.SetB, "strong link") },
                new(joining, EvidenceRole.Witness, "joins the two links"),
            ],
            Eliminations = [.. updated.Skip(mark)],
            Note = $"{link1.Name} and {link2.Name} share {joining.Name}, so they cannot both be "
                 + $"{symbol.Value}. One of the far ends therefore is.",
        });
    }
}
