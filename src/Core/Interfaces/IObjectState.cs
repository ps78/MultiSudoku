namespace SudokuLib.Interfaces;

// Note: this interface & class is not used at the moment. It might make sense to use it as base
// class for objects implementing the Invalidate() method

public interface IObjectState<T> : IInvalidatable
{
    public bool Valid { get; }
    public void MarkValid();
    public T Clone();
}

public abstract class ObjectState<T> : IObjectState<T>
{
    public bool Valid { get; private set; } = false;
    public void Invalidate() => Valid = false;
    public void MarkValid() => Valid = true;
    public abstract T Clone();
    
}