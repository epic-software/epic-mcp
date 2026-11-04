using System.Security.Cryptography;
using System.Text.Json;
using Epic.Domain.Reviews.PullRequest;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Epic.Labs.Findings.Persistence;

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
        databasePath = FindingsDatabase.ResolvePath(databasePath);
        await FindingsDatabaseMigrator.ApplyAsync(databasePath, cancellationToken);
        var options = new DbContextOptionsBuilder<FindingsDbContext>()
            .UseSqlite(FindingsDatabase.ConnectionString(databasePath)).Options;
        var store = new FindingSqlRepository(new PooledDbContextFactory<FindingsDbContext>(options));
        await store.ImportAsync(id, enriched.Validate(), request.Validate().Revision, finding.GetProperty("createdAt").GetDateTimeOffset(),
            finding.GetProperty("updatedAt").GetDateTimeOffset(), cancellationToken);
        return id;
    }
}
