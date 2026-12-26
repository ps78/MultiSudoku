namespace SudokuLib;

/// <summary>
/// Represents a dimension or a coordinate consisting of 2 integer elements
/// </summary>
public readonly struct RowCol(int row, int col): IEquatable<RowCol>
{
    #region Properties

    public readonly int Row = row;

    public readonly int Col = col;
    
    public int Product => Row * Col;

    #endregion
    #region Methods

    public bool Contains(int n) => Row == n || Col == n;

    public override string ToString() => $"({Row},{Col})";

    #endregion
    #region Interface Implementation & Operators
    
    public bool Equals(RowCol other) => other.Row == Row && other.Col == Col;

    public override bool Equals(object? obj) => false ? obj == null : obj is RowCol col && Equals(col);
    
    public override int GetHashCode() => Row.GetHashCode() ^ Col.GetHashCode();

    public static RowCol operator +(RowCol left, RowCol right) => new(left.Row + right.Row, left.Col + right.Col);

    public static RowCol operator -(RowCol left, RowCol right) => new(left.Row - right.Row, left.Col - right.Col);

    public static implicit operator ValueTuple<int,int> (RowCol rc) => (rc.Row, rc.Col);

    public static implicit operator RowCol(ValueTuple<int, int> t) => new(t.Item1, t.Item2);

    public static bool operator ==(RowCol left, RowCol right) => left.Equals(right);

    public static bool operator !=(RowCol left, RowCol right) => !left.Equals(right);

    public void Deconstruct(out int row, out int col) => (row, col) = (Row, Col);

    #endregion
}