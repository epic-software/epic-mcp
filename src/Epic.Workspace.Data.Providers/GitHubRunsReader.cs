using System.Globalization;
using System.Text.Json;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Reads the GitHub Actions runs of one repository by its stable ID, and the jobs of a run.
/// </summary>
/// <remarks>
/// A run states the repository it belongs to, and a job the run and the attempt. An answer about another repository or
/// run, or about a later attempt, is refused, and a fact a caller can do without is left out when it is not usable.
/// </remarks>
internal sealed class GitHubRunsReader(HostedProviderHttp http)
{
    private const int PageSize = 100;
    private const int MaximumJobPages = 100;

    /// <summary>
    /// The largest page of runs accepted, in bytes. GitHub repeats the repository and its owner in every run, so a page
    /// of 100 runs can pass the cap of other metadata. The page size is fixed, so a caller could not get around that.
    /// </summary>
    private const int MaximumRunPageBytes = 16 * 1024 * 1024;

    /// <summary>
    /// The longest name, title, path or branch passed on, in UTF-16 units. Longer text counts as absent.
    /// </summary>
    private const int MaximumTextLength = 1024;

    /// <summary>
    /// The longest status, conclusion, event or login passed on, in UTF-16 units. Longer text counts as absent.
    /// </summary>
    private const int MaximumWordLength = 100;

    /// <summary>
    /// Reads one page of the runs, newest first.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="repository">The repository resolved through that connection.</param>
    /// <param name="page">The number of the page, from 1.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="WorkspaceProviderException">
    /// GitHub did not answer the page, or the answer is incomplete, malformed or about another repository.
    /// </exception>
    internal async Task<HostedRunPage> ListAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, int page,
        CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        HostedProviderRoute route = GitHubHostedGitProvider.RepositoryRoute(id,
            string.Create(CultureInfo.InvariantCulture, $"/actions/runs?per_page={PageSize}&page={page}&exclude_pull_requests=true"), "/actions/runs");
        JsonElement payload = await http.JsonAsync(HostedReadAccess.Runs(connection, id), route, MaximumRunPageBytes, cancellationToken)
            .ConfigureAwait(false);
        long count = AnnouncedCount(payload);
        HostedRun[] runs = HostedGitJson.Array(payload, "workflow_runs").Select(run => ReadRun(id, run)).ToArray();
        return runs.Length <= PageSize ? new(count, runs)
            : throw WorkspaceProviderException.InvalidMetadata("GitHub returned more runs than a page holds.");
    }

    /// <summary>
    /// Reads one run and then every page of the jobs of the attempt it states.
    /// </summary>
    /// <param name="connection">The normalized provider connection.</param>
    /// <param name="repository">The repository resolved through that connection.</param>
    /// <param name="runId">The positive ID of the run.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="WorkspaceProviderException">
    /// GitHub hides the run or did not complete the list of jobs, or an answer is malformed, about another repository
    /// or run, or about a later attempt.
    /// </exception>
    internal async Task<HostedRunDetail> ReadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, long runId,
        CancellationToken cancellationToken)
    {
        string id = repository.Identity.NativeRepositoryId;
        ProviderCredentialRequest access = HostedReadAccess.Runs(connection, id);
        HostedProviderRoute route = GitHubHostedGitProvider.RepositoryRoute(id,
            string.Create(CultureInfo.InvariantCulture, $"/actions/runs/{runId}?exclude_pull_requests=true"), "/actions/runs/{run_id}");
        HostedRun run = ReadRun(id, await http.JsonAsync(access, route, HostedProviderHttp.ResponseLimit, cancellationToken).ConfigureAwait(false));
        return run.Id == runId ? new(run, await ReadJobsAsync(access, id, run, cancellationToken).ConfigureAwait(false))
            : throw WorkspaceProviderException.Unavailable("GitHub returned a different run.");
    }

    private async Task<HostedRunJob[]> ReadJobsAsync(ProviderCredentialRequest access, string id, HostedRun run, CancellationToken cancellationToken)
    {
        var jobs = new List<HostedRunJob>();
        var seen = new HashSet<long>();
        for (int page = 1; page <= MaximumJobPages; page++)
        {
            HostedProviderRoute route = GitHubHostedGitProvider.RepositoryRoute(id,
                string.Create(CultureInfo.InvariantCulture, $"/actions/runs/{run.Id}/attempts/{run.Attempt}/jobs?per_page={PageSize}&page={page}"),
                "/actions/runs/{run_id}/attempts/{attempt}/jobs");

            // A later page that GitHub hides leaves the list unfinished, which says nothing about the run.
            Func<WorkspaceProviderException, WorkspaceProviderException>? whenHidden = page == 1 ? null : _ => IncompleteJobs();

            // The page read takes a 200 only, as the reads of the runs do. GitHub states no continuation header.
            (JsonElement payload, _) = await http.JsonPageAsync(access, route, whenHidden, cancellationToken).ConfigureAwait(false);
            long count = AnnouncedCount(payload);
            JsonElement[] entries = HostedGitJson.Array(payload, "jobs").ToArray();
            if (entries.Length > PageSize)
            {
                throw WorkspaceProviderException.InvalidMetadata("GitHub returned more jobs than a page holds.");
            }

            int previousCount = jobs.Count;
            foreach (JsonElement entry in entries)
            {
                // A job that moves to a later page while the list is read is kept as it was first seen.
                HostedRunJob job = ReadJob(run, entry);
                if (seen.Add(job.Id))
                {
                    jobs.Add(job);
                }
            }

            if (jobs.Count > count && entries.Length == PageSize)
            {
                // A full page need not be the last one, and a count that is already passed cannot tell.
                break;
            }

            if (jobs.Count >= count)
            {
                return jobs.ToArray();
            }

            if (jobs.Count == previousCount)
            {
                // A page without a new job is a list that does not advance.
                break;
            }
        }

        throw IncompleteJobs();
    }

    private static HostedRun ReadRun(string repositoryId, JsonElement run)
    {
        long id = RequiredNumber(run, "id");
        string repository = HostedGitJson.NumericId(HostedGitJson.Member(HostedGitJson.Member(run, "repository"), "id"))
            ?? throw InvalidIdentity();
        if (repository != repositoryId)
        {
            throw WorkspaceProviderException.Unavailable("GitHub returned a run of a different repository.");
        }

        return new(id, RequiredNumber(run, "run_attempt"), HostedGitJson.ObjectId(run, "head_sha"))
        {
            Number = HostedGitJson.OptionalPositiveNumber(run, "run_number"),
            WorkflowName = HostedGitJson.OptionalText(run, "name", MaximumTextLength),
            WorkflowPath = HostedGitJson.OptionalText(run, "path", MaximumTextLength),
            Title = HostedGitJson.OptionalText(run, "display_title", MaximumTextLength),
            Branch = HostedGitJson.OptionalText(run, "head_branch", MaximumTextLength) is { } branch
                && GitBranchName.IsValid(GitBranchName.Prefix + branch) ? branch : null,
            Event = HostedGitJson.OptionalText(run, "event", MaximumWordLength),
            Actor = ReadActor(run),
            Status = HostedGitJson.OptionalText(run, "status", MaximumWordLength),
            Conclusion = HostedGitJson.OptionalText(run, "conclusion", MaximumWordLength),
            CreatedAt = HostedGitJson.OptionalTime(run, "created_at"),
            StartedAt = HostedGitJson.OptionalTime(run, "run_started_at"),
            UpdatedAt = HostedGitJson.OptionalTime(run, "updated_at")
        };
    }

    /// <summary>
    /// Reads who started the attempt. The actor of the run stands in only when GitHub names nobody for the attempt,
    /// so an unusable login is never replaced by that of another person.
    /// </summary>
    private static string? ReadActor(JsonElement run) =>
        run.TryGetProperty(IsStated(run, "triggering_actor") ? "triggering_actor" : "actor", out JsonElement actor)
            ? HostedGitJson.OptionalText(actor, "login", MaximumWordLength)
            : null;

    private static HostedRunJob ReadJob(HostedRun run, JsonElement job)
    {
        long id = RequiredNumber(job, "id");
        if (RequiredNumber(job, "run_id") != run.Id)
        {
            throw WorkspaceProviderException.Unavailable("GitHub returned a job of a different run.");
        }

        // A job that was not run again can keep the number of the earlier attempt it ran in.
        long? attempt = IsStated(job, "run_attempt") ? RequiredNumber(job, "run_attempt") : null;
        if (attempt > run.Attempt)
        {
            throw WorkspaceProviderException.Unavailable("GitHub returned a job of a later attempt.");
        }

        return new(id)
        {
            Attempt = attempt,
            Name = HostedGitJson.OptionalText(job, "name", MaximumTextLength),
            Status = HostedGitJson.OptionalText(job, "status", MaximumWordLength),
            Conclusion = HostedGitJson.OptionalText(job, "conclusion", MaximumWordLength),
            StartedAt = HostedGitJson.OptionalTime(job, "started_at"),
            CompletedAt = HostedGitJson.OptionalTime(job, "completed_at"),
            Steps = IsStated(job, "steps") ? HostedGitJson.Array(job, "steps").Select(ReadStep).ToArray() : []
        };
    }

    private static HostedRunStep ReadStep(JsonElement step) => step.ValueKind == JsonValueKind.Object
        ? new()
        {
            Name = HostedGitJson.OptionalText(step, "name", MaximumTextLength),
            Status = HostedGitJson.OptionalText(step, "status", MaximumWordLength),
            Conclusion = HostedGitJson.OptionalText(step, "conclusion", MaximumWordLength),
            StartedAt = HostedGitJson.OptionalTime(step, "started_at"),
            CompletedAt = HostedGitJson.OptionalTime(step, "completed_at")
        }
        : throw WorkspaceProviderException.InvalidMetadata("GitHub returned an invalid step of a job.");

    private static bool IsStated(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement property) && property.ValueKind != JsonValueKind.Null;

    private static long RequiredNumber(JsonElement value, string name) =>
        HostedGitJson.OptionalPositiveNumber(value, name) ?? throw InvalidIdentity();

    private static long AnnouncedCount(JsonElement payload) =>
        HostedGitJson.Member(payload, "total_count") is { ValueKind: JsonValueKind.Number } total
            && total.TryGetInt64(out long count) && count >= 0
            ? count
            : throw WorkspaceProviderException.InvalidMetadata("GitHub returned an invalid count of runs or jobs.");

    private static WorkspaceProviderException InvalidIdentity() =>
        WorkspaceProviderException.InvalidMetadata("GitHub returned an invalid identity of a run or a job.");

    private static WorkspaceProviderException IncompleteJobs() =>
        WorkspaceProviderException.Unavailable("GitHub did not complete the list of jobs.");
}
