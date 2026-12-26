namespace SudokuLib.Cli;

/// <summary>
/// A minimal command-line parser: a verb, positional arguments, and <c>--name value</c> options.
/// <para>
/// Deliberately hand-rolled. The CLI is a thin front for the Api layer and is expected to shrink
/// once the web UIs exist, so it carries no argument-parsing dependency.
/// </para>
/// </summary>
public class Args
{
    #region Fields

    private readonly Dictionary<string, string?> _options = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _positional = [];

    #endregion

    #region Public properties and methods

    /// <summary>
    /// The verb, or an empty string when none was given.
    /// </summary>
    public string Command { get; } = "";

    /// <summary>
    /// Arguments after the verb that are not options.
    /// </summary>
    public IReadOnlyList<string> Positional => _positional;

    public Args(string[] args)
    {
        int i = 0;
        if (args.Length > 0 && !args[0].StartsWith("--"))
        {
            Command = args[0];
            i = 1;
        }

        for (; i < args.Length; i++)
        {
            if (args[i].StartsWith("--"))
            {
                string name = args[i][2..];
                // an option is a flag unless the next token is a value
                string? value = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : null;
                _options[name] = value;
            }
            else
            {
                _positional.Add(args[i]);
            }
        }
    }

    /// <summary>
    /// Whether the option was given at all, with or without a value.
    /// </summary>
    public bool Has(string name) => _options.ContainsKey(name);

    /// <summary>
    /// The option's value, or <paramref name="fallback"/> when it was not given.
    /// </summary>
    public string? String(string name, string? fallback = null) =>
        _options.TryGetValue(name, out var value) && value is not null ? value : fallback;

    /// <summary>
    /// The option's value as an integer.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not a number.</exception>
    public int Int(string name, int fallback)
    {
        string? raw = String(name);
        if (raw is null)
            return fallback;
        if (!int.TryParse(raw, out int value))
            throw new ArgumentException($"--{name} expects a number, got '{raw}'.");
        return value;
    }

    /// <summary>
    /// The option's value as an integer, or null when it was not given — for an option where "not
    /// given" is a different answer from every number, such as one end of a range.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not a number.</exception>
    public int? OptionalInt(string name) => String(name) is null ? null : Int(name, 0);

    /// <summary>
    /// A flag: true when present, unless it was given an explicit <c>false</c>.
    /// </summary>
    public bool Flag(string name, bool fallback = false)
    {
        if (!_options.TryGetValue(name, out var value))
            return fallback;
        return value is null || !bool.TryParse(value, out bool parsed) || parsed;
    }

    /// <summary>
    /// The positional argument at the given index, or null.
    /// </summary>
    public string? At(int index) => index < _positional.Count ? _positional[index] : null;

    /// <summary>
    /// The positional argument at the given index.
    /// </summary>
    /// <exception cref="ArgumentException">It was not given.</exception>
    public string Require(int index, string name) =>
        At(index) ?? throw new ArgumentException($"Missing argument <{name}>.");

    #endregion
}
