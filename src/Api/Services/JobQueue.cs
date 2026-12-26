using System.Collections.Concurrent;

namespace SudokuLib.Api.Services;

/// <summary>
/// State of a background job.
/// </summary>
public enum JobStatus
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Cancelled
}

/// <summary>
/// A background job and, once it is done, its result.
/// </summary>
public record JobDto<TResult>(
    string Id,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    TResult? Result,
    string? Error) where TResult : class;

/// <summary>
/// Runs work that is too slow to hold an HTTP request open for, and lets the caller poll for it.
/// <para>
/// Two things in this application are unbounded: a full human solve, which takes between 300 ms and
/// 34 seconds on a 5-cross because the slowest cases are the ones no technique cracks; and building
/// a puzzle up from an empty board, where the generator places a clue, counts the solutions and
/// starts again. Neither belongs on a request thread, so a caller starts a job, gets an id back
/// immediately, and asks about it afterwards.
/// </para>
/// <para>
/// Jobs live in memory and are dropped when the process restarts, which is the right trade for a
/// single-user desktop tool. Finished jobs are evicted once <see cref="MaxCompletedJobs"/> is
/// exceeded, oldest first, so a long session does not grow without bound.
/// </para>
/// <para>
/// <b>Cancellation is only as good as the work.</b> Every job carries a token and
/// <see cref="Cancel"/> signals it, but a job that never looks at its token runs to the end and is
/// reported as whatever it produced. Only expose a cancel route for a queue whose work observes it
/// — a button that says Stop and does not is worse than no button.
/// </para>
/// </summary>
/// <typeparam name="TResult">What the work produces, and what a finished job carries.</typeparam>
public abstract class JobQueue<TResult> where TResult : class
{
    #region Fields

    /// <summary>
    /// How many finished jobs to keep around for polling before evicting the oldest.
    /// </summary>
    public const int MaxCompletedJobs = 64;

    private readonly ConcurrentDictionary<string, Job> _jobs = new();

    #endregion

    #region Public properties and methods

    /// <summary>
    /// Runs work in the background and returns the job immediately.
    /// <para>
    /// Takes the work rather than a request so that a caller which needs more than the plain use
    /// case — rating a stored puzzle also writes the result — can supply it. That work usually needs
    /// a scope, and a queue that lives for the whole process is the wrong place to know about
    /// scopes, so the caller keeps that knowledge and this keeps the job bookkeeping.
    /// </para>
    /// </summary>
    public JobDto<TResult> Start(Func<CancellationToken, TResult> work)
    {
        var job = new Job(Guid.NewGuid().ToString("n"));
        _jobs[job.Id] = job;

        job.Task = Task.Run(() =>
        {
            job.Status = JobStatus.Running;
            try
            {
                job.Result = work(job.Cancellation.Token);
                job.Status = JobStatus.Succeeded;
            }
            catch (OperationCanceledException)
            {
                job.Status = JobStatus.Cancelled;
            }
            catch (Exception ex)
            {
                job.Error = ex.Message;
                job.Status = JobStatus.Failed;
            }
            finally
            {
                job.CompletedAt = DateTimeOffset.UtcNow;
                job.Cancellation.Dispose();
                Evict();
            }
        });

        return job.ToDto();
    }

    /// <summary>
    /// The current state of a job, or null if the id is unknown or the job has been evicted.
    /// </summary>
    public JobDto<TResult>? Get(string id) => _jobs.TryGetValue(id, out var job) ? job.ToDto() : null;

    /// <summary>
    /// Every job still being tracked, newest first.
    /// </summary>
    public IReadOnlyList<JobDto<TResult>> GetAll() =>
        [.. _jobs.Values.OrderByDescending(j => j.CreatedAt).Select(j => j.ToDto())];

    /// <summary>
    /// Asks a job to stop, and reports it as it stands. Null if the id is unknown.
    /// <para>
    /// The job is not finished when this returns: it ends where its work next looks at the token,
    /// and it reports <see cref="JobStatus.Cancelled"/> then. A job that has already finished is
    /// left as it is — the answer it produced is still the answer.
    /// </para>
    /// </summary>
    public JobDto<TResult>? Cancel(string id)
    {
        if (!_jobs.TryGetValue(id, out var job))
            return null;

        // Disposed the moment the work stops, so a cancel arriving after that is a no-op rather
        // than an ObjectDisposedException out of a route nobody could have called any earlier.
        try
        {
            if (job.CompletedAt is null)
                job.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // it finished between the check and the cancel
        }

        return job.ToDto();
    }

    #endregion

    #region Private and protected members

    /// <summary>
    /// Drops the oldest finished jobs once too many have piled up. Running jobs are never evicted.
    /// </summary>
    private void Evict()
    {
        var completed = _jobs.Values
            .Where(j => j.CompletedAt is not null)
            .OrderByDescending(j => j.CompletedAt)
            .Skip(MaxCompletedJobs)
            .ToList();

        foreach (var job in completed)
            _jobs.TryRemove(job.Id, out _);
    }

    private class Job(string id)
    {
        public readonly string Id = id;
        public readonly DateTimeOffset CreatedAt = DateTimeOffset.UtcNow;
        public readonly CancellationTokenSource Cancellation = new();

        public volatile JobStatus Status = JobStatus.Pending;
        public DateTimeOffset? CompletedAt;
        public TResult? Result;
        public string? Error;
        public Task? Task;

        public JobDto<TResult> ToDto() => new(Id, Status.ToString(), CreatedAt, CompletedAt, Result, Error);
    }

    #endregion
}
