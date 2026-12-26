namespace SudokuLib.Api.Services;

/// <summary>
/// Runs <see cref="PuzzleService.Build"/> off the request thread, so it can be stopped.
/// <para>
/// Building used to be served inline, on the grounds that it is brute-force solves rather than
/// human ones. That holds for tightening a puzzle that is nearly proper already, and not at all for
/// starting from an empty board of a composed shape: the generator places a clue, counts the
/// solutions, and starts again wherever that led nowhere, which on a three-grid figure is half a
/// minute of work with no upper bound on it. A person who has just watched thirty seconds go by
/// wants a way out, and an inline request offers none — the search runs to the end whatever the
/// browser does.
/// </para>
/// <para>
/// So it is a job, and unlike a human solve this one is genuinely cancellable: the token reaches
/// the generator's own loops, which check it between attempts. Stopping takes about as long as one
/// brute-force solve, which is tens of milliseconds.
/// </para>
/// </summary>
public class BuildJobQueue(PuzzleService puzzles) : JobQueue<BuildResultDto>
{
    /// <summary>
    /// Starts a build in the background and returns the job immediately.
    /// </summary>
    /// <exception cref="KeyNotFoundException">Unknown geometry id.</exception>
    /// <exception cref="ArgumentException">The value string has the wrong length or an unknown symbol.</exception>
    public JobDto<BuildResultDto> Start(BuildRequestDto request)
    {
        // fail fast on a malformed request, while the caller is still listening. Starting a job that
        // is certain to fail would answer 202 and report the mistake only to whoever polls.
        _ = puzzles.Create(request.GeometryId, request.Values, request.Name);

        return Start(token => puzzles.Build(request, token));
    }
}
