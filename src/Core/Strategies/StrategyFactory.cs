namespace SudokuLib.Strategies;

public class StrategyFactory
{
    private readonly static Type[] _allTypes;

    static StrategyFactory()
    {
        var strategyType = typeof(ISolverStrategy);
        _allTypes = AppDomain.CurrentDomain
            .GetAssemblies()
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => strategyType.IsAssignableFrom(type) && 
                           !type.IsInterface && 
                           !type.IsAbstract &&
                            type.GetConstructor([]) != null)
            .ToArray();
    }

    private static ISolverStrategy CreateInstance(Type type)
    {
        if (Activator.CreateInstance(type) is ISolverStrategy instance)
            return instance; 
        else
            throw new ArgumentException($"Cannot create instance of type {type}");
    }

    /// <summary>
    /// Returns all strategies within the given difficulty level 
    /// ordered by difficulty and priority
    /// Only returns strategies with a parameterless constructor
    /// </summary>
    public static IEnumerable<ISolverStrategy> Create(
                        SolverStrategyLevel minLevel = SolverStrategyLevel.Beginner, 
                        SolverStrategyLevel maxLevel = SolverStrategyLevel.Expert)
    {
        return _allTypes
            .Select(CreateInstance)
            .Where(s => s.Level >= minLevel && s.Level <= maxLevel)
            .OrderBy(s => (int)s.Level * 1000000 + s.Priority);
    }
}