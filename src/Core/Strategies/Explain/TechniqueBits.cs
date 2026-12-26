namespace SudokuLib.Strategies.Explain;

/// <summary>
/// The technique catalogue as bit positions, so that "which techniques did this solve use" can be
/// one integer rather than a list.
///
/// <para>
/// A solve's technique list is a set, it is never longer than the catalogue, and the corpus reuses
/// the same sets over and over — three million puzzles draw on a few thousand distinct ones. A set
/// of forty flags fits in a <see cref="long"/> with room to spare, which is what makes "requires
/// this technique and nothing outside that set" two bitwise tests instead of a join.
/// </para>
/// <para>
/// The bit index is the technique's position in <see cref="StrategyFactory.Create()"/> order —
/// cheapest first, the order the solver tries them in. That order is already part of what
/// <c>TechniqueMapper.CatalogueHash</c> hashes, so a technique that is added, dropped or re-scored
/// moves the bits *and* changes the hash: a stored mask is only ever read back beside the hash it
/// was written under, and one from an older catalogue is ignored rather than misread.
/// </para>
/// </summary>
public static class TechniqueBits
{
    #region Fields

    private static readonly string[] _slugs;
    private static readonly Dictionary<string, int> _indexBySlug;
    private static readonly Dictionary<string, string> _slugByName;

    #endregion
    #region Constructors

    static TechniqueBits()
    {
        var strategies = StrategyFactory.Create().ToArray();

        // The sign bit is left alone: SQLite's INTEGER is signed, and a mask that can go negative
        // turns every stored comparison into a question about two's complement.
        if (strategies.Length > MaxTechniques)
            throw new InvalidOperationException(
                $"The catalogue has {strategies.Length} techniques and a mask holds {MaxTechniques}. " +
                "Widen the mask before adding another.");

        _slugs = [.. strategies.Select(TechniqueCatalogue.SlugOf)];
        _indexBySlug = new Dictionary<string, int>(StringComparer.Ordinal);
        _slugByName = new Dictionary<string, string>(StringComparer.Ordinal);

        for (int index = 0; index < strategies.Length; index++)
        {
            _indexBySlug[_slugs[index]] = index;
            _slugByName[strategies[index].Name] = _slugs[index];
        }
    }

    #endregion
    #region Public properties and methods

    /// <summary>How many techniques a mask can hold.</summary>
    public const int MaxTechniques = 63;

    /// <summary>Every slug, in bit order — which is the order the solver tries them in.</summary>
    public static IReadOnlyList<string> Slugs => _slugs;

    /// <summary>How many techniques the catalogue holds.</summary>
    public static int Count => _slugs.Length;

    /// <summary>The bit position of a technique.</summary>
    /// <exception cref="KeyNotFoundException">No technique has that slug.</exception>
    public static int IndexOf(string slug)
        => _indexBySlug.TryGetValue(slug, out int index)
            ? index
            : throw new KeyNotFoundException($"No technique '{slug}'.");

    /// <inheritdoc cref="IndexOf(string)"/>
    public static bool TryIndexOf(string slug, out int index)
        => _indexBySlug.TryGetValue(slug, out index);

    /// <summary>A mask holding one technique.</summary>
    /// <exception cref="KeyNotFoundException">No technique has that slug.</exception>
    public static long BitOf(string slug) => 1L << IndexOf(slug);

    /// <summary>A mask holding every named technique.</summary>
    /// <exception cref="KeyNotFoundException">One of the slugs names no technique.</exception>
    public static long MaskOf(IEnumerable<string> slugs)
    {
        long mask = 0;
        foreach (string slug in slugs)
            mask |= BitOf(slug);
        return mask;
    }

    /// <summary>
    /// A mask holding every named technique, or false when one of them names nothing.
    /// </summary>
    public static bool TryMaskOf(IEnumerable<string> slugs, out long mask)
    {
        mask = 0;
        foreach (string slug in slugs)
        {
            if (!_indexBySlug.TryGetValue(slug, out int index))
                return false;

            mask |= 1L << index;
        }

        return true;
    }

    /// <summary>The techniques a mask holds, in bit order. Bits above the catalogue are ignored.</summary>
    public static IReadOnlyList<string> SlugsOf(long mask)
    {
        var slugs = new List<string>();
        for (int index = 0; index < _slugs.Length; index++)
            if ((mask & (1L << index)) != 0)
                slugs.Add(_slugs[index]);
        return slugs;
    }

    /// <summary>
    /// The slug of a technique known by its display name, or null when no technique has that name.
    ///
    /// <para>
    /// <c>Rating.StrategyCounts</c> is keyed by <see cref="ISolverStrategy.Name"/> rather than by
    /// slug, so reading a stored solve back means coming in through this door. A name that no
    /// longer maps — a technique renamed since the rating was taken — returns null, and every
    /// caller treats that as "this rating cannot be trusted to say what it used" rather than
    /// guessing.
    /// </para>
    /// </summary>
    public static string? SlugForName(string name)
        => _slugByName.TryGetValue(name, out string? slug) ? slug : null;

    /// <summary>
    /// A mask for techniques known by their display names, or null when any of them no longer maps.
    ///
    /// <para>
    /// Null rather than a partial mask on purpose: a mask missing a technique the solve actually
    /// used would claim the puzzle needs less than it does, and that is the one direction this must
    /// not fail in.
    /// </para>
    /// </summary>
    public static long? MaskOfNames(IEnumerable<string> names)
    {
        long mask = 0;
        foreach (string name in names)
        {
            if (!_slugByName.TryGetValue(name, out string? slug))
                return null;

            mask |= 1L << _indexBySlug[slug];
        }

        return mask;
    }

    #endregion
}
