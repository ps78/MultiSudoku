using System.Text.RegularExpressions;

namespace SudokuLib.Api.Services;

/// <summary>
/// Turns a name a person typed into the url-safe id it is stored under.
/// <para>
/// Shared rather than written twice, because a collection and a composed shape both get their id
/// this way and the two must agree: an id is what every link and every foreign key names, so two
/// slightly different rules would be two slightly different ids for the same name.
/// </para>
/// </summary>
public static partial class Slugs
{
    /// <summary>
    /// A url-safe id from a name: lowercase, words joined by hyphens, nothing else kept. Empty when
    /// the name holds nothing a slug can be made of.
    /// </summary>
    public static string From(string text)
    {
        string slug = SlugCharacters().Replace((text ?? "").Trim().ToLowerInvariant(), "-").Trim('-');

        while (slug.Contains("--"))
            slug = slug.Replace("--", "-");

        return slug.Length <= 64 ? slug : slug[..64].Trim('-');
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex SlugCharacters();
}
