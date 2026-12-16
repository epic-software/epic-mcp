using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework.Sessions;

/// <summary>
/// Joins associations within their workspace and retains reference identities across edits.
/// </summary>
/// <param name="db">The operation-owned context.</param>
public sealed class DesignerWorkItemSession(DbContext db) : IDesignerWorkItemWriter
{
    /// <inheritdoc />
    public Task<bool> ScenarioExistsAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken) =>
        db.Set<ScenarioRow>()
            .AnyAsync(row => row.WorkspaceId == workspaceId && row.DomainId == domainId && row.Id == scenarioId, cancellationToken);

    /// <inheritdoc />
    public Task<bool> RequirementExistsAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken) =>
        db.Set<RequirementRow>()
            .AnyAsync(row => row.WorkspaceId == workspaceId && row.Id == requirementId, cancellationToken);

    /// <inheritdoc />
    public async Task<WorkItemReference[]> ScenarioWorkItemsAsync(Guid workspaceId, string domainId, string scenarioId,
        CancellationToken cancellationToken)
    {
        IQueryable<WorkItemReferenceRow> rows =
            from link in db.Set<ScenarioWorkItemRow>()
            join reference in db.Set<WorkItemReferenceRow>()
                on new { link.WorkspaceId, Id = link.WorkItemReferenceId } equals new { reference.WorkspaceId, reference.Id }
            where link.WorkspaceId == workspaceId && link.DomainId == domainId && link.ScenarioId == scenarioId
            orderby reference.Id
            select reference;
        List<WorkItemReferenceRow> loaded = await rows.ToListAsync(cancellationToken).ConfigureAwait(false);
        return loaded.Select(Map).ToArray();
    }

    /// <inheritdoc />
    public async Task<(string RequirementId, WorkItemReference Reference)[]> RequirementWorkItemsAsync(Guid workspaceId, string[] requirementIds,
        CancellationToken cancellationToken)
    {
        if (requirementIds.Length == 0)
        {
            return [];
        }

        var rows =
            from link in db.Set<RequirementWorkItemRow>()
            join reference in db.Set<WorkItemReferenceRow>()
                on new { link.WorkspaceId, Id = link.WorkItemReferenceId } equals new { reference.WorkspaceId, reference.Id }
            where link.WorkspaceId == workspaceId && requirementIds.Contains(link.RequirementId)
            orderby link.RequirementId, reference.Id
            select new { link.RequirementId, Reference = reference };
        var loaded = await rows.ToListAsync(cancellationToken).ConfigureAwait(false);
        return loaded.Select(row => (row.RequirementId, Map(row.Reference))).ToArray();
    }

    /// <inheritdoc />
    public async Task<Guid> SaveReferenceAsync(Guid workspaceId, Guid providerConnectionId, string externalId, string title,
        CancellationToken cancellationToken)
    {
        WorkItemReferenceRow? existing = await db.Set<WorkItemReferenceRow>().SingleOrDefaultAsync(row => row.WorkspaceId == workspaceId
            && row.ProviderConnectionId == providerConnectionId && row.ExternalId == externalId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            var row = new WorkItemReferenceRow
            {
                WorkspaceId = workspaceId,
                Id = Guid.NewGuid(),
                ProviderConnectionId = providerConnectionId,
                ExternalId = externalId,
                Title = title
            };
            db.Add(row);
            return row.Id;
        }

        db.Entry(existing).Property(row => row.Title).CurrentValue = title;
        return existing.Id;
    }

    /// <inheritdoc />
    public Task LinkAsync(ScenarioWorkItemLink link, CancellationToken cancellationToken) => AddIfMissingAsync(
        new ScenarioWorkItemRow
        {
            WorkspaceId = link.WorkspaceId,
            DomainId = link.DomainId,
            ScenarioId = link.ScenarioId,
            WorkItemReferenceId = link.WorkItemReferenceId
        },
        [link.WorkspaceId, link.DomainId, link.ScenarioId, link.WorkItemReferenceId], cancellationToken);

    /// <inheritdoc />
    public Task LinkAsync(RequirementWorkItemLink link, CancellationToken cancellationToken) => AddIfMissingAsync(
        new RequirementWorkItemRow
        {
            WorkspaceId = link.WorkspaceId,
            RequirementId = link.RequirementId,
            WorkItemReferenceId = link.WorkItemReferenceId
        },
        [link.WorkspaceId, link.RequirementId, link.WorkItemReferenceId], cancellationToken);

    /// <inheritdoc />
    public Task UnlinkAsync(ScenarioWorkItemLink link, CancellationToken cancellationToken) =>
        RemoveAsync<ScenarioWorkItemRow>([link.WorkspaceId, link.DomainId, link.ScenarioId, link.WorkItemReferenceId], cancellationToken);

    /// <inheritdoc />
    public Task UnlinkAsync(RequirementWorkItemLink link, CancellationToken cancellationToken) =>
        RemoveAsync<RequirementWorkItemRow>([link.WorkspaceId, link.RequirementId, link.WorkItemReferenceId], cancellationToken);

    private async Task AddIfMissingAsync<T>(T row, object[] key, CancellationToken cancellationToken) where T : class
    {
        if (await db.Set<T>().FindAsync(key, cancellationToken).ConfigureAwait(false) is null)
        {
            db.Add(row);
        }
    }

    private async Task RemoveAsync<T>(object[] key, CancellationToken cancellationToken) where T : class
    {
        if (await db.Set<T>().FindAsync(key, cancellationToken).ConfigureAwait(false) is { } row)
        {
            db.Remove(row);
        }
    }

    private static WorkItemReference Map(WorkItemReferenceRow row) =>
        new(row.WorkspaceId, row.Id, row.ProviderConnectionId, row.ExternalId, row.Title);
}
