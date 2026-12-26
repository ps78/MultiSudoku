namespace SudokuLib.Strategies.Explain;

/// <summary>
/// Receives the premise behind each firing of a technique.
///
/// Collection is off unless a sink is attached to <see cref="StrategyBase.Evidence"/>, and the
/// strategies report through <c>Evidence?.Report(new PatternInstance(this) { ... })</c>. Everything
/// inside that argument — the annotation lists included — is short-circuited when the property is
/// null, so a solve that does not want evidence allocates nothing and computes nothing extra. That
/// is also why this takes a built instance rather than a factory delegate: a lambda would force the
/// compiler to allocate a display class for the captured locals whether or not it ever ran.
/// </summary>
public interface IEvidenceSink
{
    void Report(PatternInstance instance);
}
