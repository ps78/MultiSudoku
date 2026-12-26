namespace SudokuLib.Strategies.Explain;

/// <summary>
/// The obvious sink: keeps every reported instance in order.
/// </summary>
public sealed class EvidenceCollector : IEvidenceSink
{
    private readonly List<PatternInstance> _instances = [];

    public IReadOnlyList<PatternInstance> Instances => _instances;

    public PatternInstance? Last => _instances.Count == 0 ? null : _instances[^1];

    public void Report(PatternInstance instance) => _instances.Add(instance);

    public void Clear() => _instances.Clear();
}
