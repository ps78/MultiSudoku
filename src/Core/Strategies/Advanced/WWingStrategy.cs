namespace SudokuLib.Strategies.Advanced;

/// <summary>
/// See here https://www.ahr-sudoku.de/solving.php/technic/W%20Wing
/// </summary>
public class WWingStrategy() :
    StrategyBase("W-Wing", StrategyType.PencilMark, SolverStrategyLevel.Advanced, 152,
                 true, false)
{
    protected override void ApplyStrategy(MultiSudoku sudoku, ref List<CellSymbolGroup> updated)
    {
        foreach (Sudoku subSudoku in sudoku)
            // look for 'base' strong pair
            foreach (var part in subSudoku.GetPartitions(PartitionType.RowColumn))
                foreach (var strongPair in part.GetStrongPairs())
                {
                    // find naked pairs in the perpendicular partitions through the pair-cells
                    var crossPart1 = strongPair.Cell1.GetPartitions(part.Type.Perpendicular(), subSudoku).First();
                    var crossPart2 = strongPair.Cell2.GetPartitions(part.Type.Perpendicular(), subSudoku).First();

                    foreach (var p1 in crossPart1.GetIsolatedPairs())
                        foreach (var p2 in crossPart2.GetIsolatedPairs())
                        {
                            bool anyUpdate = false;

                            if (p1.SymbolPair.Equals(p2.SymbolPair) && // must be the same naked pair of symbols
                                !p1.Cell.Partitions.Intersect(p2.Cell.Partitions).Any() && // with no common partitions
                                (p1.Cell != strongPair.Cell1) && (p2.Cell != strongPair.Cell2) && // different cells than the base cells
                                (p1.Symbol1 == strongPair.Symbol || p1.Symbol2 == strongPair.Symbol)
                                )
                            {
                                // candidate of the symbol not in the base row can be deleted from the 
                                // intersections of the row/col through the two cells
                                var isec1 = p1.Cell.Row(subSudoku).Intersect(p2.Cell.Col(subSudoku)).First();
                                var isec2 = p1.Cell.Col(subSudoku).Intersect(p2.Cell.Row(subSudoku)).First();

                                var symbolToClear = p1.Symbols.First(s => s != strongPair.Symbol);
                                int mark = updated.Count;

                                if (isec1.PencilMarks.Clear(symbolToClear))
                                {
                                    updated.Add((isec1, [symbolToClear]));
                                    anyUpdate = true;
                                }
                                if (isec2.PencilMarks.Clear(symbolToClear))
                                {
                                    updated.Add((isec2, [symbolToClear]));
                                    anyUpdate = true;
                                }

                                if (anyUpdate)
                                    Report(new PatternInstance(this)
                                    {
                                        Cells =
                                        [
                                            new(p1.Cell, EvidenceRole.Pincer),
                                            new(p2.Cell, EvidenceRole.Pincer),
                                            new(strongPair.Cell1, EvidenceRole.Pattern, "link end"),
                                            new(strongPair.Cell2, EvidenceRole.Pattern, "link end"),
                                        ],
                                        Candidates =
                                        [
                                            .. new[] { p1.Cell, p2.Cell }.SelectMany(c =>
                                                p1.Symbols.Select(s =>
                                                    new CandidateNote(c, s, EvidenceRole.Pattern))),
                                            new(strongPair.Cell1, strongPair.Symbol, EvidenceRole.SetA),
                                            new(strongPair.Cell2, strongPair.Symbol, EvidenceRole.SetA),
                                        ],
                                        Links =
                                        [
                                            new(strongPair.Cell1, strongPair.Cell2, strongPair.Symbol,
                                                LinkKind.Strong),
                                        ],
                                        Partitions = [new(part, EvidenceRole.Witness,
                                            $"holds {strongPair.Symbol.Value} in just two cells")],
                                        Eliminations = [.. updated.Skip(mark)],
                                        Note = $"One end of the link is {strongPair.Symbol.Value}, which "
                                             + $"forces the pincer that sees it to {symbolToClear.Value}. "
                                             + $"So one of the two pincers is {symbolToClear.Value}.",
                                    });
                            }

                            if (anyUpdate)
                                return;
                        }
                }
    } 
}
