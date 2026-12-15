using System.Text.Json;
using Epic.Reviews.Live;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>Immutable local checkpoints keep private evidence outside legacy acceptance and registration paths.</summary>
public sealed class ScanJournal(IDbContextFactory<ReviewsDbContext> factory)
{
    /// <summary>A scan can create at most one proof and one Finding. Both share the Flag's identity.</summary>
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<ScanCheckpoint>(row =>
        {
            row.ToTable("ReviewScans");
            row.HasKey(x => new { x.ScanId, x.Sequence });
            row.HasIndex(x => new { x.Scope, x.Queued });
        });
        model.Entity<ScanFlag>(row =>
        {
            row.ToTable("ReviewScanFlags");
            row.HasKey(x => new { x.ScanId, x.FlagId });
            row.HasOne<ScanCheckpoint>().WithMany().HasForeignKey(x => new { x.ScanId, x.Sequence });
        });
        model.Entity<ScanProof>(row =>
        {
            row.ToTable("ReviewVerificationRuns");
            row.HasKey(x => new { x.ScanId, x.FlagId });
            row.HasIndex(x => x.ScanId).IsUnique();
            row.HasOne<ScanFlag>().WithOne().HasForeignKey<ScanProof>(x => new { x.ScanId, x.FlagId });
        });
        model.Entity<ScanFinding>(row =>
        {
            row.ToTable("ReviewScanFindings");
            row.HasKey(x => x.FindingId);
            row.HasOne<ScanProof>().WithOne().HasForeignKey<ScanFinding>(x => new { x.ScanId, x.FlagId });
        });
    }

    /// <summary>Use a partition per server, authenticated person and local workspace.</summary>
    public ReviewScan[] Read(string scope, Guid? id = null)
    {
        using ReviewsDbContext db = factory.CreateDbContext();
        IQueryable<ScanCheckpoint> rows = db.Set<ScanCheckpoint>().AsNoTracking().Where(x => x.Scope == scope);
        if (id.HasValue)
        {
            rows = rows.Where(x => x.ScanId == id.Value);
        }

        return rows.Where(x => !db.Set<ScanCheckpoint>().Any(y => y.ScanId == x.ScanId && y.Sequence > x.Sequence))
            .OrderByDescending(x => x.Queued).Take(20).Select(x => x.Payload).AsEnumerable()
            .Select(x => JsonSerializer.Deserialize<ReviewScan>(x, JsonSerializerOptions.Web)!).ToArray();
    }

    /// <summary>A single transaction adds evidence and the checkpoint that exposes it to Live review.</summary>
    public void Append(string scope, ReviewScan scan, int? assignment = null)
    {
        using ReviewsDbContext db = factory.CreateDbContext();
        Guid id = scan.Manifest.ScanId;
        db.Add(new ScanCheckpoint(id, scan.Step.Sequence, scope, scan.QueuedAt.UtcTicks, JsonSerializer.Serialize(scan, JsonSerializerOptions.Web)));
        if (assignment is int i && scan.Assignments[i] is { Verdict: "flag" } flag)
        {
            db.Add(new ScanFlag(id, scan.FlagId(i), scan.Step.Sequence, JsonSerializer.Serialize(flag, JsonSerializerOptions.Web)));
        }

        if (scan.Step.Phase == "Completed" && scan.Verification is { } run)
        {
            db.Add(new ScanProof(id, run.FlagId, run.Head, run.Branch, scan.Account.Owner, run.Result.Model,
                run.Result.Finished.UtcTicks, JsonSerializer.Serialize(run, JsonSerializerOptions.Web)));
            if (scan.Finding is { } finding)
            {
                db.Add(new ScanFinding(finding.FindingId, id, run.FlagId, JsonSerializer.Serialize(finding, JsonSerializerOptions.Web)));
            }
        }

        db.SaveChanges();
    }

    private sealed record ScanCheckpoint(Guid ScanId, int Sequence, string Scope, long Queued, string Payload);
    private sealed record ScanFlag(Guid ScanId, Guid FlagId, int Sequence, string Payload);
    private sealed record ScanProof(Guid ScanId, Guid FlagId, string Head, string Branch, string Actor, string Model, long Finished, string Payload);
    private sealed record ScanFinding(Guid FindingId, Guid ScanId, Guid FlagId, string Payload);
}
