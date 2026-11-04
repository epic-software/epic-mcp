using System.Globalization;
using System.Text.Json;
using Epic.Domain.Reviews.Flag;
using Epic.Application.Findings;
using Epic.Mcp;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql.Findings;

/// <summary>Commits local Flag decisions with the Finding they produce.</summary>
internal sealed class WorkspaceFlagReview(IDbContextFactory<EpicDbContext> factory) : IWorkspaceFlagReview
{
    /// <inheritdoc/>
    public async ValueTask DecideAsync(string id, bool accept, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: false);
        using var enlistment = db.Database.UseTransaction(transaction);
        var row = await db.Database.SqlQuery<RetainedFlag>($"""
            SELECT id AS Id, repository_key AS RepositoryKey, pull_request_reference AS PullRequestReference,
                status AS Status, title AS Title, description AS Description, severity AS Severity,
                raised_by AS RaisedBy, raised_at AS RaisedAt, evidence_json AS Evidence,
                source_json AS Source, report_bytes AS Report
            FROM imported_flags WHERE id = {id}
            """).SingleOrDefaultAsync(cancellationToken)
            ?? throw new ArgumentException("Flag does not exist.", nameof(id));
        var status = accept ? "Accepted" : "Dismissed";
        if (row.Status == status)
            return;
        if (row.Status != "Raised")
            throw new InvalidOperationException("This Flag already has a different decision.");

        var content = JsonSerializer.Deserialize<EvidencePayloadV1>(row.Evidence, ModuleContract.Json)
            ?? throw new InvalidDataException("The Flag evidence is missing.");
        var revision = new Epic.Domain.Reviews.Base.ConcernContentRevision(
            new(new(new(row.RepositoryKey)), new("legacy-flag:" + id)), 1,
            content.ToContent(row.Title, row.Description, row.Severity), row.Report, row.Source);
        var flag = Flag.Raise(new(id), new(row.PullRequestReference), revision,
            DateTimeOffset.Parse(row.RaisedAt, CultureInfo.InvariantCulture), row.RaisedBy);
        var operation = new Epic.Domain.Reviews.OperationKey("workspace-flag:" + id);
        var actor = Environment.UserName;
        var now = DateTimeOffset.UtcNow;
        string? findingId = null;
        if (accept)
        {
            var result = flag.Accept(new(Guid.NewGuid().ToString("N")), operation, actor, now);
            var finding = await FindingSqlRepository.AddFindingAsync(db, result.InitialFinding, cancellationToken);
            finding.PullRequestReference = row.PullRequestReference;
            findingId = finding.FindingId;
            await db.SaveChangesAsync(cancellationToken);
        }
        else
        {
            flag.Dismiss(operation, actor, now);
        }

        await db.Database.ExecuteSqlAsync($"""
            UPDATE imported_flags SET status = {status}, finding_id = {findingId},
                decided_at = {now.ToString("O")}, updated_at = {now.ToString("O")}
            WHERE id = {id}
            """, cancellationToken);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO flag_review_decisions (flag_id, decided_by) VALUES ({id}, {actor})
            """, cancellationToken);
        transaction.Commit();
    }

    private sealed record RetainedFlag(string Id, string RepositoryKey, string PullRequestReference,
        string Status, string Title, string Description, string Severity, string RaisedBy, string RaisedAt,
        string Evidence, string Source, byte[] Report);
}
