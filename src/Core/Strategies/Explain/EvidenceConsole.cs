namespace SudokuLib.Strategies.Explain;

/// <summary>
/// Renders a <see cref="PatternInstance"/> through the console printer, for verifying by eye what
/// a strategy claims its premise is.
///
/// <see cref="Sudoku.Print"/> and <see cref="Sudoku.PrintMarks"/> have offered three colours since
/// long before this feature — yellow and green through the <see cref="Sudoku.HighlightYellow"/> /
/// <see cref="Sudoku.HighlightGreen"/> sets, red through a parameter — and nothing ever populated
/// them. Ten roles do not fit in three colours, so they are folded: green for the premise, yellow
/// for what qualifies it, red for what changes.
/// </summary>
public static class EvidenceConsole
{
    /// <summary>
    /// Paints an instance onto the puzzle and prints every grid with its pencil marks.
    /// </summary>
    public static void Print(MultiSudoku sudoku, PatternInstance instance)
    {
        Apply(sudoku, instance);

        Console.WriteLine($"{instance.Strategy.Name}  ({instance.Strategy.Level}, score {instance.Strategy.Priority})");
        if (instance.Note is not null)
            Console.WriteLine($"  {instance.Note}");

        var red = instance.Eliminations
            .Concat(instance.Placements.Select(p => new CellSymbolGroup(p.Cell, [p.Symbol])))
            .ToArray();

        foreach (var grid in sudoku)
        {
            Console.WriteLine($"Sudoku {grid.Name}");
            grid.PrintMarks(red);
        }

        foreach (var link in instance.Links)
            Console.WriteLine($"  link {link}");
    }

    /// <summary>
    /// Fills the puzzle's highlight sets from an instance, clearing whatever was there before.
    ///
    /// A cell of a MultiSudoku belongs to several grids, so each highlight is pushed into every
    /// grid that owns the cell — otherwise a shared cell would come out coloured in one grid and
    /// plain in the other, which reads as a bug in the strategy rather than in the printer.
    /// </summary>
    public static void Apply(MultiSudoku sudoku, PatternInstance instance)
    {
        Clear(sudoku);

        foreach (var note in instance.Cells)
            Add(note.Cell, note.Cell.PencilMarks.GetMarksSet(), note.Role);

        foreach (var note in instance.Candidates)
            Add(note.Cell, [note.Symbol], note.Role);

        foreach (var note in instance.Partitions)
            foreach (var cell in note.Partition)
                if (cell.Empty)
                    Add(cell, cell.PencilMarks.GetMarksSet(), note.Role);

        void Add(Cell cell, IEnumerable<Symbol> symbols, EvidenceRole role)
        {
            var group = new CellSymbolGroup(cell, symbols);

            foreach (var grid in cell.Sudokus)
                switch (role)
                {
                    // the premise: the cells the argument is actually about
                    case EvidenceRole.Pattern or EvidenceRole.SetA or EvidenceRole.Pivot or EvidenceRole.Pincer:
                        grid.HighlightGreen.Add(group);
                        break;

                    // what qualifies it: the other side, the fin, the extras, the absence claims
                    case EvidenceRole.SetB or EvidenceRole.Fin or EvidenceRole.Extra or EvidenceRole.Witness:
                        grid.HighlightYellow.Add(group);
                        break;

                    // Target and Placed are printed red, which is a parameter rather than a set
                    default:
                        break;
                }
        }
    }

    /// <summary>Empties both highlight sets on every grid. Nothing else clears them.</summary>
    public static void Clear(MultiSudoku sudoku)
    {
        foreach (var grid in sudoku)
        {
            grid.HighlightYellow.Clear();
            grid.HighlightGreen.Clear();
        }
    }
}
