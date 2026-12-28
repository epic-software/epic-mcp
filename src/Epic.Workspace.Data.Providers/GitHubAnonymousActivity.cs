using System.Globalization;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Reuses short-lived anonymous GitHub activity checks and backs off as the shared quota runs low.
/// </summary>
internal sealed class GitHubAnonymousActivity(TimeProvider clock)
{
    private const int CacheCapacity = 16;
    private const int RequestLimit = 36;
    private const int OtherReadsReserve = 24;
    private static readonly TimeSpan s_observationLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_requestWindow = TimeSpan.FromHours(1);

    private readonly Dictionary<View, Observations> _views = new();
    private readonly Queue<long> _requests = new();
    private readonly Lock _sync = new();
    private DateTimeOffset _pausedUntil;

    /// <summary>
    /// Restores completed checks for the same admitted view and lets the provider retry only unfinished checks.
    /// </summary>
    internal async Task ReadAsync(WorkspaceProviderConnection connection, HostedRemoteIdentity repository, string branch,
        IReadOnlyList<GitObjectId> commits, HostedGitActivity activity, Func<Observations, CancellationToken, Task> fill,
        CancellationToken cancellationToken)
    {
        var view = new View(connection, repository, branch, string.Join(',', commits.Select(commit => commit.Value)));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Observations observations;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task? pending;
            lock (_sync)
            {
                if (GetObservations(view) is not { } available)
                {
                    activity.MarkIncomplete();
                    return;
                }

                observations = available;
                pending = observations.Pending;
                if (pending is null)
                {
                    observations.Pending = completion.Task;
                    break;
                }
            }

            await pending.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            foreach ((string sha, int? pull) in observations.Links)
            {
                activity.RecordCommit(sha, pull);
            }

            await fill(observations, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach ((string sha, int? pull) in activity.Commits)
            {
                observations.Links[sha] = pull;
            }

            lock (_sync)
            {
                observations.Pending = null;
                completion.SetResult();
            }
        }
    }

    // A view whose request is still running remains available to other requests for that same view.
    private Observations? GetObservations(View view)
    {
        long now = clock.GetTimestamp();
        if (_views.TryGetValue(view, out Observations? existing))
        {
            if (existing.Pending is not null || clock.GetElapsedTime(existing.Started, now) < s_observationLifetime)
            {
                return existing;
            }
        }
        else if (_views.Count == CacheCapacity)
        {
            View? oldest = _views.Where(item => item.Value.Pending is null)
                .OrderBy(item => item.Value.Started).Select(item => item.Key).FirstOrDefault();
            if (oldest is null)
            {
                return null;
            }

            _views.Remove(oldest);
        }

        var observations = new Observations(now);
        _views[view] = observations;
        return observations;
    }

    /// <summary>
    /// Pauses new reads when the IP address has little anonymous quota left.
    /// </summary>
    internal void ObserveQuota(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? values)
            || !int.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out int remaining)
            || remaining > OtherReadsReserve)
        {
            return;
        }

        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset until = response.Headers.TryGetValues("X-RateLimit-Reset", out IEnumerable<string>? resets)
            && long.TryParse(resets.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out long reset)
            && reset > now.ToUnixTimeSeconds() && reset <= (now + s_requestWindow).ToUnixTimeSeconds()
                ? DateTimeOffset.FromUnixTimeSeconds(reset)
                : now + s_observationLifetime;
        lock (_sync)
        {
            // Parallel responses can arrive out of order.
            if (until > _pausedUntil)
            {
                _pausedUntil = until;
            }
        }
    }

    /// <summary>
    /// Reserves one HTTP attempt within this host's rolling allowance for anonymous activity.
    /// </summary>
    internal void ReserveRequest()
    {
        lock (_sync)
        {
            long now = clock.GetTimestamp();
            while (_requests.TryPeek(out long started) && clock.GetElapsedTime(started, now) >= s_requestWindow)
            {
                _requests.Dequeue();
            }

            if (_requests.Count >= RequestLimit || clock.GetUtcNow() < _pausedUntil)
            {
                throw WorkspaceProviderException.Unavailable("The anonymous GitHub activity request budget is exhausted.");
            }

            _requests.Enqueue(now);
        }
    }

    private sealed record View(WorkspaceProviderConnection Connection, HostedRemoteIdentity Repository, string Branch, string Commits);

    /// <summary>
    /// Retains only positive link evidence and the SHAs whose checks completed within this observation lifetime.
    /// </summary>
    internal sealed class Observations(long started)
    {
        internal long Started { get; } = started;
        internal Task? Pending { get; set; }
        internal Dictionary<string, int?> Links { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> Completed { get; } = new(StringComparer.Ordinal);
    }
}
