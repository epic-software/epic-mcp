using System.Text.Json;
using Epic.Application.Findings;
using Epic.Domain.Reviews.PullRequest;
using Epic.Mcp;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql.Findings;

/// <summary>Projects the persisted checkout and pull request associations for Workspace.</summary>
internal sealed class WorkspaceReviewCatalog(IDbContextFactory<EpicDbContext> factory) : IWorkspaceReviewCatalog
{
    /// <inheritdoc/>
    public async ValueTask<WorkspaceReviewRepository[]> ReadAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var checkouts = await db.Database.SqlQueryRaw<Checkout>("""
            SELECT w.name AS WorkspaceName, a.checkout_name AS RepositoryName, a.checkout_path AS CheckoutPath,
                r.legacy_key AS RepositoryKey, r.short_name AS ShortName
            FROM epic_workspace_repositories a
            JOIN epic_workspaces w ON w.id = a.workspace_id
            JOIN epic_repositories r ON r.id = a.repository_id
            ORDER BY w.name, a.checkout_name
            """).ToListAsync(cancellationToken);
        var keys = checkouts.Select(x => x.RepositoryKey).OfType<string>().GroupBy(x => x).Where(x => x.Count() == 1).Select(x => x.Key).ToArray();
        var pulls = await db.Set<PullRequest>().AsNoTracking()
            .Select(x => new { RepositoryKey = EF.Property<string>(x, PullRequestConfiguration.RepositoryKey), Observation = x })
            .Where(x => keys.Contains(x.RepositoryKey))
            .OrderBy(x => x.RepositoryKey).ThenBy(x => x.Observation.Number).ThenBy(x => x.Observation.ExternalReference)
            .ToListAsync(cancellationToken);
        var findings = await db.Set<FindingRow>().AsNoTracking()
            .Where(x => x.PullRequestReference != null && keys.Contains(x.RepositoryKey))
            .OrderBy(x => x.FindingId)
            .Join(FindingDisplayNumber.Query(db), finding => finding.FindingId, number => number.FindingId,
                (x, display) => new { x.RepositoryKey, x.PullRequestReference, x.FindingId, display.Number,
                    x.CurrentRevision.Title, x.CurrentRevision.ShortDescription, x.CurrentRevision.Severity })
            .ToListAsync(cancellationToken);
        var byPull = findings.ToLookup(x => (x.RepositoryKey, x.PullRequestReference), x => new WorkspaceReviewFinding(x.FindingId, FindingDisplayNumber.Format(x.Number), x.Title, x.ShortDescription, x.Severity));
        var byRepository = pulls.ToLookup(x => x.RepositoryKey, x =>
        {
            var observation = x.Observation;
            return new WorkspaceReviewPullRequest(observation.Number, observation.ExternalReference, observation.Title,
                observation.Status, observation.IsDraft, observation.WebUrl?.AbsoluteUri, observation.ObservedAtUtc,
                byPull[(x.RepositoryKey, observation.Reference)].ToArray());
        });
        return checkouts.Select(x => new WorkspaceReviewRepository(x.WorkspaceName, x.RepositoryName,
            x.ShortName, x.CheckoutPath, x.RepositoryKey is null ? [] : byRepository[x.RepositoryKey].ToArray())).ToArray();
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceFinding[]> ReadFindingsAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var checkouts = await db.Database.SqlQueryRaw<RepositoryLabel>("""
            SELECT r.legacy_key AS RepositoryKey, coalesce(r.short_name, a.checkout_name) AS Name
            FROM epic_repositories r
            LEFT JOIN epic_workspace_repositories a ON a.repository_id = r.id
            WHERE r.legacy_key IS NOT NULL
            """).ToListAsync(cancellationToken);
        var labels = checkouts.ToLookup(x => x.RepositoryKey, x => x.Name);
        var origins = (await db.Database.SqlQueryRaw<FlagAttributionProjection>("""
            SELECT f.id AS FlagId, f.repository_key AS RepositoryKey, f.finding_id AS FindingId,
                f.raised_by AS RaisedBy, f.raised_at AS RaisedAt, n.number AS Number
            FROM imported_flags f JOIN flag_display_numbers n ON n.flag_id = f.id
            WHERE f.status = 'Accepted'
            """).ToListAsync(cancellationToken))
            .ToDictionary(x => (x.RepositoryKey, x.FindingId, (string?)x.FlagId));
        var rows = await db.Set<FindingRow>().AsNoTracking()
            .OrderByDescending(x => x.CreatedUtcTicks).ThenBy(x => x.FindingId)
            .Join(FindingDisplayNumber.Query(db), finding => finding.FindingId, number => number.FindingId,
                (x, display) => new
            {
                x.FindingId, display.Number, x.RepositoryKey, x.SourceFlagId, x.CreatedUtcTicks, x.UpdatedUtcTicks,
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
                CurrentMetadata = x.CurrentRevision.BlockMetadata
            }).ToListAsync(cancellationToken);
        return rows.Select(x => new WorkspaceFinding(x.FindingId, FindingDisplayNumber.Format(x.Number), x.RepositoryKey,
            labels[x.RepositoryKey].Distinct().Take(2).ToArray() is [var label] ? label : null,
            x.PullRequestNumber, x.Url?.AbsoluteUri, x.Branch, x.SourceFlagId, new(x.CreatedUtcTicks, TimeSpan.Zero),
            new(x.UpdatedUtcTicks, TimeSpan.Zero), WithEvidence(x.Initial, x.InitialEvidence, x.InitialMetadata),
            WithEvidence(x.Current, x.CurrentEvidence, x.CurrentMetadata),
            origins.TryGetValue((x.RepositoryKey, x.FindingId, x.SourceFlagId), out var origin)
                ? new WorkspaceFlagAttribution(origin.RaisedBy, DateTimeOffset.Parse(origin.RaisedAt,
                    System.Globalization.CultureInfo.InvariantCulture), FormatFlagNumber(origin.Number))
                : null)).ToArray();
    }

    /// <inheritdoc/>
    public async ValueTask<WorkspaceFlag[]> ReadFlagsAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var rows = await db.Database.SqlQueryRaw<FlagProjection>("""
            SELECT f.id AS Id, n.number AS Number, f.repository_key AS RepositoryKey, p.number AS PullRequestNumber,
                p.web_url AS PullRequestUrl, p.source_ref_name AS Branch, f.status AS Status,
                f.raised_at AS RaisedAt, f.raised_by AS RaisedBy, f.finding_id AS FindingId,
                f.title AS Title, f.description AS Description, f.severity AS Severity,
                f.evidence_json AS Evidence, f.source_json AS Source
            FROM imported_flags f
            JOIN flag_display_numbers n ON n.flag_id = f.id
            JOIN pull_requests p ON p.repository_key = f.repository_key AND p.reference = f.pull_request_reference
            ORDER BY f.raised_at DESC, f.id
            """).ToListAsync(cancellationToken);
        return rows.Select(row => new WorkspaceFlag(row.Id, FormatFlagNumber(row.Number), row.RepositoryKey, row.PullRequestNumber, row.PullRequestUrl,
            row.Branch, row.Status, DateTimeOffset.Parse(row.RaisedAt, System.Globalization.CultureInfo.InvariantCulture), row.FindingId,
            WithEvidence(new("legacy-flag:" + row.Id, row.Title, row.Description, row.Severity),
                JsonSerializer.Deserialize<EvidencePayloadV1>(row.Evidence, ModuleContract.Json)!, row.Source)
                with { ReporterName = row.RaisedBy })).ToArray();
    }

    private static WorkspaceFindingRevision WithEvidence(WorkspaceFindingRevision revision, byte[] payload, string? metadata) =>
        WithEvidence(revision, FindingSqlRepository.ReadEvidence(payload), metadata);

    private static WorkspaceFindingRevision WithEvidence(WorkspaceFindingRevision revision, EvidencePayloadV1 evidence, string? metadata)
    {
        var (primaryExcerptId, highlights) = ReadLegacyExcerptMetadata(metadata);
        return revision with
        {
            ChainOfEvents = evidence.ChainOfEvents?.Select(step => new WorkspaceChainStep(step.Description, step.CodeExcerptId)).ToArray(),
            CodeExcerpts = evidence.CodeExcerpts?.Select(excerpt =>
                new WorkspaceCodeExcerpt(excerpt.Id, excerpt.Reference.Path, excerpt.Reference.Lines, excerpt.Text, excerpt.Reference.Commit,
                    excerpt.Id is { } id ? highlights.GetValueOrDefault(id) ?? [] : [])).ToArray(),
            ClaimAssessment = evidence.ClaimAssessment,
            ReproductionPlan = evidence.ReproductionReport?.Plan,
            ReporterName = evidence.Reporter?.DisplayName,
            PrimaryCodeExcerptId = primaryExcerptId
        };
    }

    private static (string? PrimaryExcerptId, Dictionary<string, WorkspaceLineRange[]> Highlights) ReadLegacyExcerptMetadata(string? metadata)
    {
        var ranges = new Dictionary<string, WorkspaceLineRange[]>(StringComparer.Ordinal);
        string? primaryExcerptId = null;
        if (metadata is null)
            return (primaryExcerptId, ranges);

        try
        {
            using var document = JsonDocument.Parse(metadata);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                (!document.RootElement.TryGetProperty("finding", out var finding) &&
                 !document.RootElement.TryGetProperty("flag", out finding)) || finding.ValueKind != JsonValueKind.Object ||
                !finding.TryGetProperty("codeExcerpts", out var excerpts) || excerpts.ValueKind != JsonValueKind.Array)
                return (primaryExcerptId, ranges);

            if ((finding.TryGetProperty("reviewedExcerptId", out var primary) ||
                 finding.TryGetProperty("codeExcerptId", out primary)) && primary.ValueKind == JsonValueKind.String)
                primaryExcerptId = primary.GetString();

            foreach (var excerpt in excerpts.EnumerateArray())
            {
                if (excerpt.ValueKind != JsonValueKind.Object ||
                    !excerpt.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
                    !excerpt.TryGetProperty("highlights", out var highlights) || highlights.ValueKind != JsonValueKind.Array)
                    continue;

                var retained = new List<WorkspaceLineRange>();
                foreach (var highlight in highlights.EnumerateArray())
                {
                    if (highlight.ValueKind == JsonValueKind.Object &&
                        highlight.TryGetProperty("startLine", out var start) && start.ValueKind == JsonValueKind.Number &&
                        highlight.TryGetProperty("endLine", out var end) && end.ValueKind == JsonValueKind.Number &&
                        start.TryGetInt32(out var first) && end.TryGetInt32(out var last) && first > 0 && last >= first)
                        retained.Add(new(first, last));
                }
                ranges.TryAdd(id.GetString()!, retained.ToArray());
            }
        }
        catch (JsonException)
        {
            // Other authored block metadata does not have to contain a legacy Finding.
        }
        return (primaryExcerptId, ranges);
    }

    private static string FormatFlagNumber(long number) => FormattableString.Invariant($"FLG-{number:D4}");

    private sealed record FlagAttributionProjection(string FlagId, string RepositoryKey, string FindingId, string RaisedBy, string RaisedAt, long Number);

    private sealed record FlagProjection(string Id, long Number, string RepositoryKey, long? PullRequestNumber, string? PullRequestUrl,
        string? Branch, string Status, string RaisedAt, string RaisedBy, string? FindingId, string Title,
        string Description, string Severity, string Evidence, string Source);

    private sealed record RepositoryLabel(string RepositoryKey, string? Name);

    private sealed record Checkout(string WorkspaceName, string RepositoryName, string? CheckoutPath, string? RepositoryKey, string? ShortName);
}
