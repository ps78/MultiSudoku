namespace SudokuLib.Interfaces;

public interface IOrderedCellCollection
{
    // Elements are ordered by Id
    public IReadOnlyList<Cell> Cells { get; }

    public bool Contains(Cell cell);
}