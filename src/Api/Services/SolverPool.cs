namespace SudokuLib.Api.Services;

/// <summary>
/// Hands out brute-force solvers, one per geometry, reusing them across requests.
/// <para>
/// A <see cref="SimpleMultiSolver"/> precomputes a <c>Structure</c> from its proxy and refuses any
/// puzzle whose shape does not match it, so there has to be one solver per geometry. It also keeps
/// mutable per-solve state (<c>IterationCount</c> and the working arrays), so one instance cannot
/// serve two concurrent requests. Solvers are therefore pooled rather than shared: a caller rents
/// one, uses it, and returns it.
/// </para>
/// </summary>
public class SolverPool(GeometryCatalog catalog)
{
    #region Fields

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,
        System.Collections.Concurrent.ConcurrentBag<SimpleMultiSolver>> _pools = new();

    #endregion

    #region Public properties and methods

    /// <summary>
    /// Rents a solver for the given geometry. Dispose the returned lease to give it back.
    /// </summary>
    public Lease Rent(string geometryId)
    {
        var bag = _pools.GetOrAdd(geometryId, _ => []);

        if (!bag.TryTake(out var solver))
            solver = new SimpleMultiSolver(catalog.GetProxy(geometryId));

        return new Lease(this, geometryId, solver);
    }

    #endregion

    #region Private and protected members

    private void Return(string geometryId, SimpleMultiSolver solver) =>
        _pools.GetOrAdd(geometryId, _ => []).Add(solver);

    #endregion

    /// <summary>
    /// A rented solver. Returns itself to the pool when disposed.
    /// </summary>
    public readonly struct Lease(SolverPool pool, string geometryId, SimpleMultiSolver solver) : IDisposable
    {
        public SimpleMultiSolver Solver { get; } = solver;

        public void Dispose() => pool.Return(geometryId, Solver);
    }
}
