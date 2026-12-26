namespace SudokuLib.Strategies.Explain;

/// <summary>
/// How a technique is explained, as opposed to what it does.
/// <para>
/// There is deliberately no name here. A technique is called <see cref="ISolverStrategy.Name"/>
/// and nothing else, because that is also the key a stored rating counts it under: a second,
/// "tidied" spelling for headings is how the Learn page and a puzzle's rating came to disagree
/// about three of them, and how a technique ticked as known by one spelling never matched a
/// puzzle that used it by the other.
/// </para>
/// </summary>
/// <param name="Slug">Stable url-safe id. Pinned by hand rather than derived from
/// <see cref="ISolverStrategy.Name"/>, because a display name is free to change and a url that has
/// been linked to is not.</param>
/// <param name="Summary">One sentence, for a list.</param>
/// <param name="Description">The argument, in prose. Several paragraphs; this is the body of the
/// technique's page.</param>
/// <param name="ReferenceUrl">Where the technique is described elsewhere, for a reader who wants a
/// second account of it.</param>
public sealed record TechniqueInfo(
    string Slug,
    string Summary,
    string Description,
    string? ReferenceUrl);
