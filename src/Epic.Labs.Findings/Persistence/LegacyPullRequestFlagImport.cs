using System.Security.Cryptography;
using System.Text.Json;
using Epic.Domain.Reviews.PullRequest;
using Epic.Mcp;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Findings.Persistence;

/// <summary>Imports the retained Flag inventory for one registered pull request.</summary>
public static class LegacyPullRequestFlagImport
{
    /// <summary>Checks report integrity and commits the Flag inventory and acceptance links together.</summary>
    public static async Task<int> ApplyAsync(string databasePath, string directory, string pullRequestPath,
        CancellationToken cancellationToken = default)
    {
        var observation = JsonSerializer.Deserialize<PullRequest>(
            await File.ReadAllBytesAsync(pullRequestPath, cancellationToken), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("A pull request observation is required.");
        await FindingsDatabaseMigrator.ApplyAsync(databasePath, cancellationToken);
        var options = new DbContextOptionsBuilder<FindingsDbContext>()
            .UseSqlite(FindingsDatabase.ConnectionString(databasePath)).Options;
        await using var db = new FindingsDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var count = 0;
        foreach (var path in Directory.EnumerateFiles(directory, "flag.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            using var source = JsonDocument.Parse(await File.ReadAllBytesAsync(path, cancellationToken));
            var envelope = source.RootElement;
            if (envelope.GetProperty("format").GetString() != "epic.flag" || envelope.GetProperty("schemaVersion").GetInt32() != 1)
                throw new InvalidDataException("Expected an Epic Flag version 1 document.");
            var flag = envelope.GetProperty("flag");
            var id = flag.GetProperty("id").GetString()!;
            var owner = flag.GetProperty("pullRequest");
            var repository = owner.GetProperty("repositoryKey").GetString()!;
            if (owner.GetProperty("number").GetInt64() != observation.Number)
                throw new InvalidDataException($"Flag '{id}' belongs to another pull request.");
            var retained = await db.Set<PullRequestRow>().FindAsync([repository, observation.Reference], cancellationToken);
            if (retained is null || retained.ToDomain().TargetRepository != observation.TargetRepository)
                throw new InvalidDataException($"Flag '{id}' has no matching registered pull request.");
            if (flag.GetProperty("report").GetString() != "report.md")
                throw new InvalidDataException($"Flag '{id}' must name its adjacent report.");
            var report = await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(path)!, "report.md"), cancellationToken);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(report)), envelope.GetProperty("reportSha256").GetString(),
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Flag '{id}' report digest does not match.");

            var title = flag.GetProperty("title").GetString()!;
            var description = flag.GetProperty("shortDescription").GetString()!;
            var severity = flag.GetProperty("severity").GetString()!;
            var status = flag.GetProperty("status").GetString();
            var findingId = flag.TryGetProperty("findingId", out var findingValue) ? findingValue.GetString() : null;
            var raisedBy = flag.GetProperty("raisedBy").GetString();
            var raisedAt = flag.GetProperty("raisedAt").GetDateTimeOffset();
            var updatedAt = flag.GetProperty("updatedAt").GetDateTimeOffset();
            var decidedAt = flag.TryGetProperty("decidedAt", out var decision) && decision.ValueKind != JsonValueKind.Null
                ? decision.GetDateTimeOffset().ToString("O") : null;
            var evidence = LegacyFindingEvidence.Read(flag, flag, report);
            _ = evidence.ToContent(title, description, severity);
            var payload = JsonSerializer.Serialize(evidence, ModuleContract.Json);
            var raw = envelope.GetRawText();
            var stored = await db.Database.SqlQuery<string>($"SELECT source_json AS Value FROM imported_flags WHERE id = {id}")
                .SingleOrDefaultAsync(cancellationToken);
            if (stored is null)
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO imported_flags
                    (id, repository_key, pull_request_reference, status, title, description, severity, raised_by,
                        raised_at, updated_at, decided_at, finding_id, evidence_json, source_json, report_bytes)
                    VALUES ({id}, {repository}, {observation.Reference}, {status}, {title}, {description}, {severity}, {raisedBy},
                        {raisedAt.ToString("O")}, {updatedAt.ToString("O")}, {decidedAt}, {findingId}, {payload}, {raw}, {report})
                    """, cancellationToken);
            else if (stored != raw)
                throw new InvalidDataException($"Flag '{id}' already has different retained evidence.");

            if (findingId is not null && await db.Database.ExecuteSqlAsync($"""
                UPDATE findings SET origin_kind = 'accepted_flag', source_flag_id = {id},
                    version = version + CASE WHEN source_flag_id IS NULL THEN 1 ELSE 0 END
                WHERE finding_id = {findingId} AND repository_key = {repository}
                    AND pull_request_reference = {observation.Reference}
                    AND (source_flag_id IS NULL OR source_flag_id = {id})
                """, cancellationToken) != 1)
                throw new InvalidDataException($"Flag '{id}' has no matching accepted Finding.");
            count++;
        }
        await transaction.CommitAsync(cancellationToken);
        return count;
    }
}
