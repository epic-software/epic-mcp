using Epic.Reviews;
using Epic.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Keeps one canonical local identity across review admission and Finding registration.
/// </summary>
internal static class PullRequestObservationWriter
{
    /// <summary>
    /// Stages a provider observation in the caller's transaction.
    /// </summary>
    internal static async Task<PullRequest> StageAsync(DbContext db, string repositoryId,
        PullRequest value, CancellationToken token)
    {
        PullRequest? retained = await db.Set<PullRequest>().SingleOrDefaultAsync(row =>
            EF.Property<string>(row, PullRequestConfiguration.RepositoryId) == repositoryId &&
            EF.Property<string>(row, PullRequestConfiguration.ProviderPrKey) == value.Reference &&
            row.TargetRepository.Provider == value.TargetRepository.Provider &&
            row.TargetRepository.Organization == value.TargetRepository.Organization &&
            row.TargetRepository.NativeRepositoryId == value.TargetRepository.NativeRepositoryId, token);
        if (retained is not null)
        {
            retained.ApplyObservation(value);
            return retained;
        }

        EntityEntry<PullRequest> entry = db.Entry(value);
        entry.Property(PullRequestConfiguration.RepositoryId).CurrentValue = repositoryId;
        entry.Property(PullRequestConfiguration.ProviderPrKey).CurrentValue = value.Reference;
        entry.Property(PullRequestConfiguration.PullRequestId).CurrentValue = Guid.NewGuid().ToString("D");
        db.Add(value);
        return value;
    }

}
