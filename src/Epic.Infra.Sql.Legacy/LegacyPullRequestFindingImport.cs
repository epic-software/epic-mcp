using System.Security.Cryptography;
using System.Text.Json;
using Epic.Application.Findings;
using Epic.Domain.Reviews.Base;
using Epic.Domain.Reviews.PullRequest;
using Epic.Infra.Sql.Findings;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using DomainFinding = Epic.Domain.Reviews.Finding;

namespace Epic.Infra.Sql.Legacy;

/// <summary>Imports an explicitly selected legacy Finding and its verified pull request observation.</summary>
public static class LegacyPullRequestFindingImport
{
    /// <summary>Preserves the source identity, timestamps and report bytes and makes exact replays safe.</summary>
    public static async Task<string> ApplyAsync(string databasePath, string findingPath, string pullRequestPath,
        CancellationToken cancellationToken = default)
    {
        using var legacy = JsonDocument.Parse(await File.ReadAllBytesAsync(findingPath, cancellationToken));
        var envelope = legacy.RootElement;
        if (envelope.GetProperty("format").GetString() != "epic.finding" || envelope.GetProperty("schemaVersion").GetInt32() != 1)
            throw new InvalidDataException("Expected an Epic Finding version 1 document.");
        var document = envelope.GetProperty("document");
        var finding = document.GetProperty("finding");
        var owner = finding.GetProperty("owner");
        using var observation = JsonDocument.Parse(await File.ReadAllBytesAsync(pullRequestPath, cancellationToken));
        var pullRequest = observation.RootElement.Deserialize<PullRequest>(JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("A pull request observation is required.");
        if (owner.GetProperty("kind").GetString() != "PullRequest" || pullRequest.Number is null ||
            owner.GetProperty("pullRequestNumber").GetInt64() != pullRequest.Number)
            throw new InvalidDataException("The legacy Finding does not identify this pull request.");

        var id = finding.GetProperty("id").GetString()!;
        var repository = owner.GetProperty("repositoryKey").GetString()!;
        if (envelope.GetProperty("reportFileName").GetString() != "report.md")
            throw new InvalidDataException("The legacy Finding must name its adjacent report.md file.");
        var report = await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(findingPath))!, "report.md"),
            cancellationToken);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(report)), envelope.GetProperty("reportSha256").GetString(),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The report bytes do not match the legacy Finding digest.");

        var request = new RegisterFinding(id, finding.GetProperty("title").GetString()!,
            finding.GetProperty("shortDescription").GetString()!, pullRequest.Reference, repository,
            "legacy-finding:" + id, 1, finding.GetProperty("severity").GetString()!, Convert.ToBase64String(report),
            BlockMetadata: document.GetRawText(), PullRequest: pullRequest);
        var enriched = request with
        {
            RevisionId = request.RevisionId + ":structured",
            OptionalEvidence = LegacyFindingEvidence.Read(document, finding, report)
        };
        databasePath = EpicDatabase.ResolvePath(databasePath);
        await EpicDatabaseMigrator.ApplyAsync(databasePath, cancellationToken);
        var options = EpicDbContextFactory.Options(databasePath);
        var store = new FindingSqlRepository(new PooledDbContextFactory<EpicDbContext>(options));
        var registration = enriched.Validate();
        var original = request.Validate().Revision;
        var createdAt = finding.GetProperty("createdAt").GetDateTimeOffset();
        var updatedAt = finding.GetProperty("updatedAt").GetDateTimeOffset();
        return await store.ExecuteAsync(db => PersistAsync(db, id, registration, original, createdAt, updatedAt, cancellationToken),
            cancellationToken);
    }

    private static async Task<string> PersistAsync(EpicDbContext db, string id, FindingRegistration request,
        ConcernContentRevision original, DateTimeOffset createdAt, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        var observation = request.PullRequest ?? throw new ArgumentException("A pull request observation is required.", nameof(request));
        var repository = request.Revision.Reference.Scope.RepositoryKey.Value;
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        var target = observation.TargetRepository;
        var provider = target.Provider switch { "ado" => "AzureDevOps", "github" => "GitHub", _ => target.Provider };
        var organization = target.Organization.TrimEnd('/');
        var known = await db.Database.SqlQuery<string>($"""
            SELECT DISTINCT r.id AS Value FROM epic_repositories r
            JOIN epic_repository_remotes m ON m.repository_id = r.id
            JOIN epic_provider_connections p ON p.id = m.connection_id
            WHERE r.legacy_key = {repository} AND p.provider = {provider}
                AND rtrim(p.service_url, '/') = {organization} COLLATE NOCASE
                AND json_extract(m.repository_locator, '$.repository') = {target.NativeRepositoryId}
            """).ToListAsync(cancellationToken);
        if (known.Count != 1)
            throw new ArgumentException("The Finding owner and pull request must resolve to one registered repository.", nameof(request));

        var existing = await db.Set<FindingRow>().Include(x => x.InitialRevision).Include(x => x.CurrentRevision)
            .SingleOrDefaultAsync(x => x.FindingId == id, cancellationToken);
        var pullRequest = await FindingSqlRepository.ObservePullRequestAsync(db, repository, observation, cancellationToken);
        if (existing is not null)
        {
            if (existing.RepositoryKey != repository || existing.PullRequestReference != pullRequest.Reference ||
                existing.OwnerReference != request.Owner.Value || existing.CreatedUtcTicks != createdAt.UtcTicks)
                throw new ArgumentException("The Finding ID already refers to different imported evidence.", nameof(id));

            var initial = FindingSqlRepository.ReadRevision(existing.InitialRevision);
            var current = FindingSqlRepository.ReadRevision(existing.CurrentRevision);
            if (!Matches(initial, original) && !Matches(initial, request.Revision))
                throw new ArgumentException("The retained initial evidence differs from the import source.", nameof(id));
            if (!Matches(current, request.Revision))
            {
                if (!Matches(current, original))
                    throw new ArgumentException("The Finding already has a different current revision.", nameof(id));
                await FindingSqlRepository.AdmitRevisionAsync(db, request.Revision, cancellationToken);
                existing.CurrentRevisionId = request.Revision.Reference.RevisionId.Value;
                existing.Version = checked(existing.Version + 1);
            }
        }
        else
        {
            var finding = DomainFinding.Rehydrate(new(id), request.Owner, null, request.Revision, request.Revision,
                createdAt, updatedAt, []);
            var row = await FindingSqlRepository.AddFindingAsync(db, finding, cancellationToken);
            row.PullRequest = pullRequest;
        }

        await db.SaveChangesAsync(cancellationToken);
        transaction.Commit();
        return id;
    }

    private static bool Matches(ConcernContentRevision retained, ConcernContentRevision candidate) =>
        retained.Reference == candidate.Reference && retained.HasSameContent(candidate);
}
