using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Testing;

/// <summary>
/// Seeds caller-owned domain identities through the published EF model for persistence boundary cases.
/// </summary>
/// <remarks>No receipts or display numbers are synthesized. Use application registration when those outcomes matter.</remarks>
internal static class ReviewTestData
{
    internal static async Task<ConcernContentRevision> StageRevisionAsync(DbContext db, string repositoryId,
        ConcernContentRevision revision, CancellationToken token)
    {
        ConcernContentRevision? retained = await db.Set<ConcernContentRevision>().FindAsync([repositoryId, revision.Reference.RevisionId.Value], token);
        if (retained is not null)
        {
            return retained;
        }

        db.Entry(revision).Property("RepositoryId").CurrentValue = repositoryId;
        db.Entry(revision).Property("RevisionId").CurrentValue = revision.Reference.RevisionId.Value;
        db.Add(revision);
        return revision;
    }

    internal static async Task StageFindingAsync(DbContext db, DomainFinding finding, CancellationToken token, string repositoryId)
    {
        ConcernContentRevision initial = await StageRevisionAsync(db, repositoryId, finding.InitialContentRevision, token);
        ConcernContentRevision current = finding.CurrentContentRevisionId == initial.Reference ? initial
            : await StageRevisionAsync(db, repositoryId, finding.CurrentContentRevision, token);
        EntityEntry<DomainFinding> entry = db.Entry(finding);
        entry.Property("RepositoryId").CurrentValue = repositoryId;
        entry.Property("InitialRevisionId").CurrentValue = initial.Reference.RevisionId.Value;
        entry.Property("CurrentRevisionId").CurrentValue = current.Reference.RevisionId.Value;
        entry.Reference(item => item.InitialContentRevision).CurrentValue = initial;
        entry.Reference(item => item.CurrentContentRevision).CurrentValue = current;
        db.Add(finding);
    }
}
