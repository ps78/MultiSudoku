namespace SudokuLib.Api.Services;

/// <summary>
/// Runs human solves off the request thread.
/// <para>
/// A full human solve of a 5-cross puzzle takes between 300 ms and 34 seconds, and the slowest
/// cases are the ones that fail — every technique is exhausted before the solver gives up. That is
/// far too long to hold an HTTP request open, so callers start a job, get an id back immediately,
/// and poll for the result.
/// </para>
/// <para>
/// Nothing here offers to stop a solve. The strategies do not take a cancellation token, so a
/// <see cref="JobQueue{TResult}.Cancel"/> would signal something nobody reads and the solve would
/// run to the end regardless; the host therefore maps no cancel route onto this queue. Building a
/// puzzle is the case where stopping does work — see <see cref="BuildJobQueue"/>.
/// </para>
/// </summary>
public class AnalysisJobQueue(PuzzleService puzzles) : JobQueue<AnalysisResultDto>
{
    /// <summary>
    /// Starts a human solve in the background and returns the job immediately.
    /// </summary>
    public JobDto<AnalysisResultDto> Start(PuzzleRequestDto request,
                                           SolverStrategyLevel level = SolverStrategyLevel.Expert,
                                           bool includeBacktracking = true)
    {
        // fail fast on a malformed request, while the caller is still listening
        _ = puzzles.Create(request.GeometryId, request.Values, request.Name);

        return Start(_ => puzzles.Analyze(request, level, includeBacktracking));
    }
}
