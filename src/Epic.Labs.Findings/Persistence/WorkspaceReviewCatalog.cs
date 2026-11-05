using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using System.Text;
using System.Text.Json;
using Epic.Labs.Findings;
using Epic.Domain.Reviews.PullRequest;
using Epic.Mcp;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Projects review records through stable repository and pull request identities.
/// </summary>
internal sealed class WorkspaceReviewCatalog(IDbContextFactory<EpicDbContext> factory) : IWorkspaceReviewCatalog
{
    /// <inheritdoc/>
    public async ValueTask<WorkspaceReviewRepository[]> ReadAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var checkouts = await db.Database.SqlQueryRaw<Checkout>("""
            SELECT w.Name AS WorkspaceName, a.CheckoutName AS RepositoryName, a.CheckoutPath,
                a.RepositoryId, r.ShortName
            FROM WorkspaceRepositories a
            JOIN Workspaces w ON w.WorkspaceId = a.WorkspaceId
            JOIN Repositories r ON r.RepositoryId = a.RepositoryId
            ORDER BY w.Name, a.CheckoutName
            """).ToListAsync(cancellationToken);
        var ids = checkouts.Select(x => x.RepositoryId).Distinct().ToArray();
        var pulls = await db.Set<PullRequest>().AsNoTracking()
            .Where(x => ids.Contains(EF.Property<string>(x, PullRequestConfiguration.RepositoryId)))
            .OrderBy(x => x.Number).ThenBy(x => x.ExternalReference)
            .Select(x => new
            {
                RepositoryId = EF.Property<string>(x, PullRequestConfiguration.RepositoryId),
                PullRequestId = EF.Property<string>(x, PullRequestConfiguration.PullRequestId),
                x.Number, x.ExternalReference, x.Title, x.Status, x.IsDraft, x.WebUrl, x.ObservedAtUtc
            }).ToListAsync(cancellationToken);
        var findings = await db.Set<FindingRow>().AsNoTracking()
            .Where(x => x.PullRequestId != null && ids.Contains(x.RepositoryId))
            .Join(FindingDisplayNumber.Query(db), finding => finding.FindingId, number => number.FindingId,
                (x, display) => new { x.PullRequestId, x.FindingId, display.Number,
                    x.CurrentRevision.Title, x.CurrentRevision.ShortDescription, x.CurrentRevision.Severity })
            .OrderBy(x => x.FindingId).ToListAsync(cancellationToken);
        var byPull = findings.ToLookup(x => x.PullRequestId,
            x => new WorkspaceReviewFinding(x.FindingId, FindingDisplayNumber.Format(x.Number), x.Title, x.ShortDescription, x.Severity));
        var byRepository = pulls.ToLookup(x => x.RepositoryId, x =>
            new WorkspaceReviewPullRequest(x.Number, x.ExternalReference, x.Title, x.Status, x.IsDraft,
                x.WebUrl?.AbsoluteUri, x.ObservedAtUtc, byPull[x.PullRequestId].ToArray()));
        return checkouts.Select(x => new WorkspaceReviewRepository(x.WorkspaceName, x.RepositoryName,
            x.ShortName, x.CheckoutPath, x.RepositoryId, byRepository[x.RepositoryId].ToArray())).ToArray();
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceFinding[]> ReadFindingsAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var labels = (await db.Database.SqlQueryRaw<RepositoryLabel>("""
            SELECT r.RepositoryId, coalesce(r.ShortName, a.CheckoutName) AS Name
            FROM Repositories r LEFT JOIN WorkspaceRepositories a ON a.RepositoryId = r.RepositoryId
            """).ToListAsync(cancellationToken)).ToDictionary(x => x.RepositoryId, x => x.Name);
        var origins = (await (
            from decision in db.Set<FlagDecisionRow>().AsNoTracking()
            join flag in db.Set<FlagRow>() on decision.FlagId equals flag.FlagId
            join display in db.Set<FlagDisplayNumber>() on flag.FlagId equals display.FlagId
            where decision.FindingId != null
            select new { FindingId = decision.FindingId!, flag.FlagId, flag.RaisedBy, flag.RaisedUtcTicks,
                flag.RaisedOffsetMinutes, display.Number }).ToListAsync(cancellationToken))
            .ToDictionary(x => x.FindingId);
        var rows = await db.Set<FindingRow>().AsNoTracking()
            .Join(FindingDisplayNumber.Query(db), finding => finding.FindingId, number => number.FindingId,
                (x, display) => new
                {
                    x.FindingId, display.Number, x.RepositoryId,
                    x.CreatedUtcTicks, x.UpdatedUtcTicks,
                    PullRequestNumber = x.PullRequest == null ? null : x.PullRequest.Number,
                    Url = x.PullRequest == null ? null : x.PullRequest.WebUrl,
                    Branch = x.PullRequest == null ? null : x.PullRequest.SourceRefName,
                    Initial = new WorkspaceFindingRevision(x.InitialRevisionId, x.InitialRevision.Title,
                        x.InitialRevision.ShortDescription, x.InitialRevision.Severity),
                    Current = new WorkspaceFindingRevision(x.CurrentRevisionId, x.CurrentRevision.Title,
                        x.CurrentRevision.ShortDescription, x.CurrentRevision.Severity),
                    InitialEvidence = x.InitialRevision.EvidencePayloadJson,
                    CurrentEvidence = x.CurrentRevision.EvidencePayloadJson,
                    InitialMetadata = x.InitialRevision.BlockMetadata,
                    CurrentMetadata = x.CurrentRevision.BlockMetadata,
                    InitialReport = x.InitialRevision.BlockMetadata == null ? null : x.InitialRevision.ReportBytes,
                    CurrentReport = x.CurrentRevision.BlockMetadata == null ? null : x.CurrentRevision.ReportBytes
                }).OrderByDescending(x => x.CreatedUtcTicks).ThenBy(x => x.FindingId).ToListAsync(cancellationToken);
        return rows.Select(x =>
        {
            origins.TryGetValue(x.FindingId, out var origin);
            return new WorkspaceFinding(x.FindingId, FindingDisplayNumber.Format(x.Number), x.RepositoryId,
                labels.GetValueOrDefault(x.RepositoryId), x.PullRequestNumber, x.Url?.AbsoluteUri, x.Branch,
                origin?.FlagId, new(x.CreatedUtcTicks, TimeSpan.Zero), new(x.UpdatedUtcTicks, TimeSpan.Zero),
                WithEvidence(x.Initial, x.InitialEvidence, x.InitialMetadata, x.InitialReport),
                WithEvidence(x.Current, x.CurrentEvidence, x.CurrentMetadata, x.CurrentReport),
                origin is null ? null : new WorkspaceFlagAttribution(origin.RaisedBy,
                    At(origin.RaisedUtcTicks, origin.RaisedOffsetMinutes), FormatFlagNumber(origin.Number)));
        }).ToArray();
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceFlag[]> ReadFlagsAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var rows = await (
            from flag in db.Set<FlagRow>().AsNoTracking()
            join display in db.Set<FlagDisplayNumber>() on flag.FlagId equals display.FlagId
            orderby flag.RaisedUtcTicks descending, flag.FlagId
            select new
            {
                flag.FlagId, display.Number, flag.RepositoryId, flag.RaisedUtcTicks, flag.RaisedOffsetMinutes, flag.RaisedBy,
                PullRequestNumber = flag.PullRequest == null ? null : flag.PullRequest.Number,
                Url = flag.PullRequest == null ? null : flag.PullRequest.WebUrl,
                Branch = flag.PullRequest == null ? null : flag.PullRequest.SourceRefName,
                Outcome = flag.Decision == null ? "Raised" : flag.Decision.Outcome,
                FindingId = flag.Decision == null ? null : flag.Decision.FindingId,
                Summary = new WorkspaceFindingRevision(flag.RevisionId, flag.Revision.Title, flag.Revision.ShortDescription, flag.Revision.Severity),
                flag.Revision.EvidencePayloadJson, Metadata = flag.Revision.BlockMetadata,
                Report = flag.Revision.BlockMetadata == null ? null : flag.Revision.ReportBytes
            }).ToListAsync(cancellationToken);
        return rows.Select(row => new WorkspaceFlag(row.FlagId, FormatFlagNumber(row.Number), row.RepositoryId,
            row.PullRequestNumber, row.Url?.AbsoluteUri, row.Branch, row.Outcome,
            At(row.RaisedUtcTicks, row.RaisedOffsetMinutes), row.FindingId,
            WithEvidence(row.Summary, row.EvidencePayloadJson, row.Metadata, row.Report) with { ReporterName = row.RaisedBy })).ToArray();
    }

    private static DateTimeOffset At(long ticks, short offset) =>
        new DateTimeOffset(ticks, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(offset));

    private static WorkspaceFindingRevision WithEvidence(WorkspaceFindingRevision revision, byte[] payload,
        string? metadata, byte[]? report)
    {
        var evidence = FindingSqlRepository.ReadEvidence(payload);
        var presentation = ReadPresentation(metadata, report, evidence.ClaimAssessment);
        return revision with
        {
            ChainOfEvents = evidence.ChainOfEvents?.Select(step => new WorkspaceChainStep(step.Description, step.CodeExcerptId)).ToArray(),
            CodeExcerpts = evidence.CodeExcerpts?.Select(excerpt =>
                new WorkspaceCodeExcerpt(excerpt.Id, excerpt.Reference.Path, excerpt.Reference.Lines, excerpt.Text, excerpt.Reference.Commit,
                    excerpt.Id is { } id ? presentation?.HighlightedRanges?.GetValueOrDefault(id) ?? [] : [])).ToArray(),
            ClaimAssessment = evidence.ClaimAssessment,
            ClaimRationale = presentation?.ClaimRationale,
            Likelihood = presentation?.Likelihood,
            ReproductionPlan = evidence.ReproductionReport?.Plan,
            ReproductionRunCount = evidence.ReproductionReport?.ExecutionRuns?.Length,
            ReporterName = evidence.Reporter?.DisplayName,
            PrimaryCodeExcerptId = presentation?.PrimaryCodeExcerptId
        };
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

    private static string FormatFlagNumber(long number) => FormattableString.Invariant($"FLG-{number:D4}");

    private sealed record RepositoryLabel(string RepositoryId, string? Name);

    private sealed record Checkout(string WorkspaceName, string RepositoryName, string? CheckoutPath, string RepositoryId, string? ShortName);
}
