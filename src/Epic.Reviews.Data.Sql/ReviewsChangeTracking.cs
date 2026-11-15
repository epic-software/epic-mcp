using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Preserves retained evidence and timestamp columns for review writes.
/// </summary>
internal static class ReviewsChangeTracking
{
    /// <summary>
    /// Projects aggregate state into its mapped persistence columns.
    /// </summary>
    /// <param name="context">The operation-owned context immediately before saving.</param>
    /// <remarks>
    /// Preserves original UTC offsets in minute columns and authored note order in ordinal columns.
    /// Does not save changes. The caller must serialize access to the context.
    /// </remarks>
    public static void PrepareChanges(DbContext context)
    {
        foreach (EntityEntry? entry in context.ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified).ToArray())
        {
            if (entry.Entity is ConcernContentRevision revision)
            {
                entry.Property("RevisionId").CurrentValue = revision.Reference.RevisionId.Value;
                entry.Property("RepositoryKey").CurrentValue = revision.Reference.Scope.RepositoryKey.Value;
                entry.Property("Title").CurrentValue = revision.Content.Title;
                entry.Property("ShortDescription").CurrentValue = revision.Content.ShortDescription;
                entry.Property("Severity").CurrentValue = revision.Content.Severity.Value;
            }
            if (entry.Entity is DomainFinding finding)
            {
                entry.Property("CreatedOffsetMinutes").CurrentValue = (short)finding.CreatedAt.Offset.TotalMinutes;
                entry.Property("UpdatedOffsetMinutes").CurrentValue = (short)finding.UpdatedAt.Offset.TotalMinutes;
                var ordinal = 0;
                foreach (Note note in finding.Notes)
                {
                    context.Entry(note).Property("Ordinal").CurrentValue = ordinal++;
                }
            }
            if (entry.Entity is Flag flag)
            {
                entry.Property("RaisedOffsetMinutes").CurrentValue = (short)flag.RaisedAt.Offset.TotalMinutes;
            }

            if (entry.Entity is FlagDecision decision)
            {
                entry.Property("DecidedOffsetMinutes").CurrentValue = (short)decision.DecidedAt.Offset.TotalMinutes;
                entry.Property("Outcome").CurrentValue = decision.FindingId is null ? "Dismissed" : "Accepted";
                entry.Property("FindingInitialRevisionId").CurrentValue = decision.AcceptedContentRevisionId?.RevisionId.Value;
            }
        }
    }


}
