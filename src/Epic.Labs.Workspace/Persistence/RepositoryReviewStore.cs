using Epic.Ports;
using Epic.Domain.Reviews.PullRequest;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Workspace.Persistence;

/// <summary>Uses an explicit review record to distinguish user intent from shared observations.</summary>
internal sealed class RepositoryReviewStore(string databasePath) : IRepositoryReviewStore
{
    /// <inheritdoc/>
    public async Task<RepositoryReviewCheckout[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        await using var db = EpicDbContextFactory.Create(databasePath);
        var organization = WorkspaceRegistration.LocalOrganizationId.ToString("D");
        var scope = workspaceId.ToString("D");
        var checkouts = await (from checkout in db.Set<WorkspaceRepositoryRow>().AsNoTracking()
            join workspace in db.Set<WorkspaceRow>() on checkout.WorkspaceId equals workspace.WorkspaceId
            join repository in db.Set<RepositoryRow>() on checkout.RepositoryId equals repository.RepositoryId
            where workspace.WorkspaceId == scope && workspace.OrganizationId == organization
            orderby workspace.Name, checkout.CheckoutName
            select new { workspace.Name, checkout.CheckoutName, checkout.CheckoutPath, checkout.RepositoryId, repository.ShortName })
            .ToListAsync(cancellationToken);
        var ids = checkouts.Select(x => x.RepositoryId).ToArray();
        var local = await (from review in db.Set<WorkspacePullRequestReviewRow>()
            join pull in db.Set<PullRequest>() on review.PullRequestId equals EF.Property<string>(pull, PullRequestConfiguration.PullRequestId)
            let repositoryId = EF.Property<string>(pull, PullRequestConfiguration.RepositoryId)
            where ids.Contains(repositoryId)
            select new { RepositoryId = repositoryId, pull.TargetRepository, Reference = EF.Property<string>(pull, PullRequestConfiguration.ProviderPrKey) })
            .ToListAsync(cancellationToken);
        var reviews = local.ToLookup(x => x.RepositoryId, x => new PullRequestIdentity(x.TargetRepository, x.Reference));
        return checkouts.Select(x => new RepositoryReviewCheckout(x.Name, x.CheckoutName, x.ShortName, x.CheckoutPath,
            x.RepositoryId, reviews[x.RepositoryId].ToArray())).ToArray();
    }

    /// <inheritdoc/>
    public async Task RetainAsync(Guid workspaceId, string repositoryId, PullRequest pull, CancellationToken cancellationToken)
    {
        await using var db = EpicDbContextFactory.Create(databasePath);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var organization = WorkspaceRegistration.LocalOrganizationId.ToString("D");
        var scope = workspaceId.ToString("D");
        var registered = await (from checkout in db.Set<WorkspaceRepositoryRow>()
            join workspace in db.Set<WorkspaceRow>() on checkout.WorkspaceId equals workspace.WorkspaceId
            where checkout.RepositoryId == repositoryId && workspace.WorkspaceId == scope && workspace.OrganizationId == organization
            select checkout).AnyAsync(cancellationToken);
        if (!registered) throw new PullRequestAccessException("The repository is no longer registered in this workspace.");
        var observation = await PullRequestObservations.StageAsync(db, repositoryId, pull, cancellationToken);
        var pullRequestId = db.Entry(observation).Property<string>(PullRequestConfiguration.PullRequestId).CurrentValue!;
        if (!await db.Set<WorkspacePullRequestReviewRow>().AnyAsync(review => review.PullRequestId == pullRequestId, cancellationToken))
            db.Add(new WorkspacePullRequestReviewRow(pullRequestId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
