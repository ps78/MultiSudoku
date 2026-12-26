namespace SudokuLib;

/// <summary>
/// Represents a symbol in a Sudoku, immutable structure
/// A symbol can be represented as integer (index into the corresponding symbol-set)
/// or as character.
/// Symbols are considered equal if the index is equal, regardless of the character value
/// </summary>
public readonly struct Symbol(char value, int index) : IEquatable<Symbol>, IEquatable<char>, IEquatable<int>
{
    #region Public Properties & Methods

    /// <summary>
    /// Character used to represent the symbol
    /// </summary>
    public readonly char Value = value;

    /// <summary>
    /// Index of the symbol in the symbol-set
    /// Index 0 is reserved for the None-Symbol, regardless of the symbolset
    /// </summary>
    public readonly int Index = index < 0 ? throw new ArgumentException("Symbol index must be >= 0") : index;

    /// <summary>
    /// True if this is a none-symbol
    /// </summary>
    public bool IsNone => Index == 0;

    public override string ToString() => $"{Value}";

    #endregion
    #region Interface Implementations 

    public bool Equals(Symbol other) => other.Index == Index && other.Value == Value;

    public bool Equals(char other) => other == Value;

    public bool Equals(int other) => other == Index;

    public override bool Equals(object? other)
    {
        if (other is int i)
            return Equals(i);
        else if (other is char c)
            return Equals(c);
        else if (other is Symbol s)
            return Equals(s);
        else 
            return false;
    }

    public override int GetHashCode() => Value.GetHashCode() ^ Index.GetHashCode(); 

    #endregion
    #region Operators

    public static bool operator ==(Symbol a, Symbol b) => a.Equals(b);

    public static bool operator !=(Symbol a, Symbol b) => !a.Equals(b);

    public static bool operator ==(Symbol s, char c) => s.Equals(c);

    public static bool operator !=(Symbol s, char c) => !s.Equals(c);

    public static bool operator ==(char c, Symbol s) => s.Equals(c);

    public static bool operator !=(char c, Symbol s) => !s.Equals(c);

    public static bool operator ==(Symbol s, int i) => s.Equals(i);

    public static bool operator !=(Symbol s, int i) => !s.Equals(i);

    public static bool operator ==(int i, Symbol s) => s.Equals(i);

    public static bool operator !=(int i, Symbol s) => !s.Equals(i);

    public static implicit operator char(Symbol s) => s.Value;

    public static implicit operator int(Symbol s) => s.Index;

    #endregion
}