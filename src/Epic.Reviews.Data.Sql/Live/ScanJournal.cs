using System.Text.Json;
using Epic.Reviews.Live;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>Immutable local checkpoints keep private evidence outside legacy acceptance and registration paths.</summary>
public sealed class ScanJournal(IDbContextFactory<ReviewsDbContext> factory)
{
    /// <summary>Each flag can have multiple attempts but only one original finding.</summary>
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
            row.HasKey(x => new { x.ScanId, x.FlagId, x.RequestId });
            row.HasOne<ScanFlag>().WithMany().HasForeignKey(x => new { x.ScanId, x.FlagId });
        });
        model.Entity<ScanFinding>(row =>
        {
            row.ToTable("ReviewScanFindings");
            row.HasKey(x => x.FindingId);
            row.HasIndex(x => new { x.ScanId, x.FlagId }).IsUnique();
            row.HasOne<ScanProof>().WithOne().HasForeignKey<ScanFinding>(x => new { x.ScanId, x.FlagId, x.RequestId });
        });
        model.Entity<ScanAction>(row =>
        {
            row.ToTable("ReviewFlagActions");
            row.HasKey(x => new { x.ScanId, x.RequestId });
            row.HasOne<ScanFlag>().WithMany().HasForeignKey(x => new { x.ScanId, x.FlagId });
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
    public void Append(string scope, ReviewScan scan, int? assignment = null, FlagReview? changed = null)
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

        if (changed is { Pending: null, History.Length: > 0 })
        {
            ReviewAction action = changed.History[^1];
            Guid request = action.Request.Id;
            db.Add(new ScanAction(id, changed.FlagId, request, changed.Revision, action.Request.Actor, action.Outcome,
                action.At.UtcTicks, JsonSerializer.Serialize(action, JsonSerializerOptions.Web)));
            if (action.Proof is { } proof)
            {
                db.Add(new ScanProof(id, proof.FlagId, proof.Head, proof.Branch, action.Request.Actor, proof.Result.Model,
                    proof.Result.Finished.UtcTicks, JsonSerializer.Serialize(proof, JsonSerializerOptions.Web), request));
                if (!action.Request.Resolution && changed.Finding is { } created)
                {
                    db.Add(new ScanFinding(created.FindingId, id, proof.FlagId, JsonSerializer.Serialize(created, JsonSerializerOptions.Web), request));
                }
            }
        }

        try
        {
            db.SaveChanges();
        }
        catch (DbUpdateException error) when (error.InnerException is Microsoft.Data.Sqlite.SqliteException { SqliteErrorCode: 19 })
        {
            throw new Epic.Reviews.Contracts.ReviewValidationException("Another process changed this review. Refresh and retry.", error);
        }
    }

    private sealed record ScanCheckpoint(Guid ScanId, int Sequence, string Scope, long Queued, string Payload);
    private sealed record ScanFlag(Guid ScanId, Guid FlagId, int Sequence, string Payload);
    private sealed record ScanProof(Guid ScanId, Guid FlagId, string Head, string Branch, string Actor, string Model, long Finished, string Payload, Guid RequestId = default);
    private sealed record ScanFinding(Guid FindingId, Guid ScanId, Guid FlagId, string Payload, Guid RequestId = default);
    private sealed record ScanAction(Guid ScanId, Guid FlagId, Guid RequestId, string Revision, string Actor, string Outcome, long At, string Payload);
}
