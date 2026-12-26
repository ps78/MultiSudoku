namespace SudokuLib.Interfaces;

/// <summary>
/// Used for classes that manage lazy-updated state must expose a 
/// way to be marked invalid if external dependencies change
/// </summary>
public interface IInvalidatable
{
    void Invalidate();
}
