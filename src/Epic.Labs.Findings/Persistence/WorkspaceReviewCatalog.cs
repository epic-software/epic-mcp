using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using System.Text;
using System.Text.Json;
using Epic.Labs.Findings;
using Epic.Labs.Findings.Domain.Flag;
using Epic.Labs.Findings.Domain.Base;
using DomainFinding = Epic.Labs.Findings.Domain.Finding;
using Epic.Domain.Reviews.PullRequest;
using Epic.Mcp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Projects review records through stable repository and pull request identities.
/// </summary>
internal sealed class WorkspaceReviewCatalog(IDbContextFactory<EpicDbContext> factory) : IWorkspaceReviewCatalog
{
    /// <inheritdoc/>
    public async ValueTask<WorkspaceReviewSnapshot> ReadAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        using var enlistment = db.Database.UseTransaction(transaction);
        var scope = workspaceId.ToString("D");
        var checkouts = db.Set<WorkspaceRepositoryRow>().Where(checkout => checkout.WorkspaceId == scope);
        var repositories = checkouts.Select(checkout => checkout.RepositoryId);
        var labels = await (from checkout in checkouts
            join repository in db.Set<RepositoryRow>() on checkout.RepositoryId equals repository.RepositoryId
            select new { repository.RepositoryId, Name = repository.ShortName ?? checkout.CheckoutName })
            .ToDictionaryAsync(row => row.RepositoryId, row => row.Name, cancellationToken);
        var pulls = await ReadPullRequestsAsync(db, repositories, cancellationToken);
        var findings = await ReadFindingsAsync(db, repositories, labels, pulls, cancellationToken);
        var flags = await ReadFlagsAsync(db, repositories, labels, pulls, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(findings, flags);
    }

    private static async Task<WorkspaceFinding[]> ReadFindingsAsync(EpicDbContext db, IQueryable<string> repositories,
        IReadOnlyDictionary<string, string> labels, IReadOnlyDictionary<string, PullRequest> pulls, CancellationToken cancellationToken)
    {
        var origins = (await db.Set<Flag>().Include(x => x.Decision)
            .Where(x => repositories.Contains(EF.Property<string>(x, "RepositoryId"))
                && x.Decision != null && x.Decision.FindingId != null)
            .Join(db.Set<FlagDisplayNumber>(), x => x.Id, number => number.FlagId, (flag, number) => new { Flag = flag, number.Number })
            .ToListAsync(cancellationToken)).ToDictionary(x => x.Flag.Decision!.FindingId!);
        var rows = await FindingSqlRepository.WithDetails(db)
            .Where(x => repositories.Contains(EF.Property<string>(x, "RepositoryId")))
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Join(db.Set<FindingDisplayNumber>(), x => x.Id, number => number.FindingId, (finding, number) => new { Finding = finding, number.Number })
            .ToListAsync(cancellationToken);
        return rows.Select(row =>
        {
            var finding = row.Finding;
            var repositoryId = db.Entry(finding).Property<string>("RepositoryId").CurrentValue!;
            var pullId = db.Entry(finding).Property<string?>("PullRequestId").CurrentValue;
            var pull = pullId is null ? null : pulls.GetValueOrDefault(pullId);
            origins.TryGetValue(finding.Id, out var origin);
            return new WorkspaceFinding(finding.Id.Value, FindingDisplayNumber.Format(row.Number), repositoryId,
                labels.GetValueOrDefault(repositoryId), pull?.Number, pull?.WebUrl?.AbsoluteUri, pull?.SourceRefName,
                finding.Origin.FlagId?.Value, finding.CreatedAt, finding.UpdatedAt,
                Revision(finding.InitialContentRevision), Revision(finding.CurrentContentRevision), origin is null ? null :
                    new WorkspaceFlagAttribution(origin.Flag.RaisedBy, origin.Flag.RaisedAt, FlagDisplayNumber.Format(origin.Number)));
        }).ToArray();
    }

    private static async Task<WorkspaceFlag[]> ReadFlagsAsync(EpicDbContext db, IQueryable<string> repositories,
        IReadOnlyDictionary<string, string> labels, IReadOnlyDictionary<string, PullRequest> pulls, CancellationToken cancellationToken)
    {
        var rows = await db.Set<Flag>().Include(x => x.DraftContentRevision).Include(x => x.Decision)
            .Where(x => repositories.Contains(EF.Property<string>(x, "RepositoryId")))
            .OrderByDescending(x => x.RaisedAt).ThenBy(x => x.Id)
            .Join(db.Set<FlagDisplayNumber>(), x => x.Id, number => number.FlagId, (flag, number) => new { Flag = flag, number.Number })
            .ToListAsync(cancellationToken);
        return rows.Select(row =>
        {
            var flag = row.Flag;
            var pullId = db.Entry(flag).Property<string?>("PullRequestId").CurrentValue;
            var pull = pullId is null ? null : pulls.GetValueOrDefault(pullId);
            var repositoryId = db.Entry(flag).Property<string>("RepositoryId").CurrentValue!;
            return new WorkspaceFlag(flag.Id.Value, FlagDisplayNumber.Format(row.Number), repositoryId,
                pull?.Number, pull?.WebUrl?.AbsoluteUri, pull?.SourceRefName, flag.State.ToString(), flag.RaisedAt,
                flag.Decision?.FindingId?.Value, Revision(flag.DraftContentRevision) with { ReporterName = flag.RaisedBy }, labels.GetValueOrDefault(repositoryId));
        }).ToArray();
    }

    private static Task<Dictionary<string, PullRequest>> ReadPullRequestsAsync(EpicDbContext db, IQueryable<string> repositories,
        CancellationToken cancellationToken) => db.Set<PullRequest>()
            .Where(pull => repositories.Contains(EF.Property<string>(pull, PullRequestConfiguration.RepositoryId)))
            .Select(pull => new { Id = EF.Property<string>(pull, PullRequestConfiguration.PullRequestId), Pull = pull })
            .ToDictionaryAsync(row => row.Id, row => row.Pull, cancellationToken);

    private static WorkspaceFindingRevision Revision(ConcernContentRevision revision)
    {
        var evidence = EvidencePayload.FromContent(revision.Content);
        var presentation = ReadPresentation(revision.BlockMetadata, revision.GetReportBytes(), evidence.ClaimAssessment);
        return new(revision.Reference.RevisionId.Value, revision.Content.Title, revision.Content.ShortDescription, revision.Content.Severity.DisplayValue,
            evidence.ChainOfEvents?.Select(step => new WorkspaceChainStep(step.Description, step.CodeExcerptId)).ToArray(),
            evidence.CodeExcerpts?.Select(excerpt => new WorkspaceCodeExcerpt(excerpt.Id, excerpt.Reference.Path, excerpt.Reference.Lines,
                excerpt.Text, excerpt.Reference.Commit, excerpt.Id is { } id ? presentation?.HighlightedRanges?.GetValueOrDefault(id) ?? [] : [])).ToArray(),
            evidence.ClaimAssessment, evidence.ReproductionReport?.Plan, evidence.Reporter?.DisplayName, presentation?.PrimaryCodeExcerptId,
            evidence.ReproductionReport?.ExecutionRuns?.Length, presentation?.ClaimRationale, presentation?.Likelihood);
    }

    private static EvidencePresentation? ReadPresentation(string? metadata, byte[]? report, string? assessment)
    {
        if (metadata is null)
            return null;

        try
        {
            using var document = JsonDocument.Parse(metadata);
            var root = document.RootElement;
            var presentation = ReadProperty(root, "evidencePresentation")?.Deserialize<EvidencePresentation>(JsonSerializerOptions.Web);
            var source = ReadProperty(root, "finding") ?? ReadProperty(root, "flag");
            if (source is null)
                return presentation;

            return (presentation ?? new(null, null)) with
            {
                ClaimRationale = ReadRationale(source.Value, assessment),
                Likelihood = ReadLikelihood(source.Value, report)
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? ReadProperty(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property)
            && property.ValueKind != JsonValueKind.Null ? property : null;

    private static string? ReadString(JsonElement value, string name) =>
        ReadProperty(value, name) is { ValueKind: JsonValueKind.String } property ? property.GetString() : null;

    private static string? ReadRationale(JsonElement source, string? assessment)
    {
        if (assessment is null || ReadProperty(source, "claimAssessment") is not { } claim)
            return null;

        var kind = ReadString(claim, "claimKind");
        var relationship = ReadString(claim, "changeRelationship");
        var rationale = ReadString(claim, "rationale");
        // An imported classification describes only the assessment it was saved with.
        return kind is not null && relationship is not null && rationale is not null
            && assessment.ReplaceLineEndings("\n") == $"{kind}\n{relationship}\n{rationale}".ReplaceLineEndings("\n")
            ? rationale : null;
    }

    private static string? ReadLikelihood(JsonElement source, byte[]? report)
    {
        if (ReadProperty(source, "likelihood") is not { } likelihood)
            return null;
        if (likelihood.ValueKind == JsonValueKind.String)
            return likelihood.GetString();
        if (report is null || ReadString(likelihood, "key") is not { Length: > 0 } key)
            return null;

        var start = $"<!-- epic-text:{key} -->";
        var end = $"<!-- /epic-text:{key} -->";
        using var reader = new StreamReader(new MemoryStream(report, writable: false));
        while (reader.ReadLine() is { } line)
        {
            if (line.Trim() != start)
                continue;

            var text = new StringBuilder();
            while (reader.ReadLine() is { } body)
            {
                var marker = body.Trim();
                if (marker == end)
                    return text.ToString().Trim();
                // A damaged block must not consume another piece of evidence.
                if (marker.StartsWith("<!-- epic-text:", StringComparison.Ordinal)
                    || marker.StartsWith("<!-- /epic-text:", StringComparison.Ordinal))
                    return null;
                text.Append(body).Append('\n');
            }
        }

        return null;
    }

    private sealed record EvidencePresentation(string? PrimaryCodeExcerptId,
        Dictionary<string, WorkspaceLineRange[]>? HighlightedRanges, string? ClaimRationale = null, string? Likelihood = null);

}
