using Epic.Designer.Data.EntityFramework.RowMappers;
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
        int? most, CancellationToken cancellationToken)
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
        var loaded = await (most is { } count ? rows.Take(count) : rows).ToListAsync(cancellationToken).ConfigureAwait(false);
        return loaded.Select(row => (row.RequirementId, Map(row.Reference))).ToArray();
    }

    /// <inheritdoc />
    public async Task<WorkItemReference?> FindReferenceAsync(Guid workspaceId, Guid providerConnectionId, string externalId,
        CancellationToken cancellationToken) =>
        await db.Set<WorkItemReferenceRow>().SingleOrDefaultAsync(row => row.WorkspaceId == workspaceId
            && row.ProviderConnectionId == providerConnectionId && row.ExternalId == externalId, cancellationToken).ConfigureAwait(false) is { } row
            ? Map(row) : null;

    /// <inheritdoc />
    public async Task<int> CountLinksAsync(Guid workspaceId, Guid referenceId, CancellationToken cancellationToken) =>
        await db.Set<ScenarioWorkItemRow>().CountAsync(row => row.WorkspaceId == workspaceId && row.WorkItemReferenceId == referenceId, cancellationToken)
            .ConfigureAwait(false)
        + await db.Set<RequirementWorkItemRow>().CountAsync(row => row.WorkspaceId == workspaceId && row.WorkItemReferenceId == referenceId,
            cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public Task<Guid> SaveReferenceAsync(Guid workspaceId, Guid providerConnectionId, string externalId, string title,
        CancellationToken cancellationToken) =>
        SaveReferenceAsync(new WorkItemReference(workspaceId, Guid.NewGuid(), providerConnectionId, externalId, title), cancellationToken);

    /// <inheritdoc />
    public async Task<Guid> SaveReferenceAsync(WorkItemReference reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        Guid? existing = await db.Set<WorkItemReferenceRow>().Where(row => row.WorkspaceId == reference.WorkspaceId
            && row.ProviderConnectionId == reference.ProviderConnectionId && row.ExternalId == reference.ExternalId)
            .Select(row => (Guid?)row.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        Guid id = existing ?? reference.Id;
        await DesignerRows.PutAsync(db, new WorkItemReferenceRow
        {
            WorkspaceId = reference.WorkspaceId,
            Id = id,
            ProviderConnectionId = reference.ProviderConnectionId,
            ExternalId = reference.ExternalId,
            Title = reference.Title,
            Provider = reference.Origin?.Provider,
            ServiceUrl = reference.Origin?.ServiceUrl,
            DisplayKey = reference.Origin?.DisplayKey,
            Url = reference.Origin?.Url,
            Organization = reference.Origin?.Organization,
            RecordedAtUtc = reference.Origin?.RecordedAtUtc,
            RecordedBy = reference.Origin?.RecordedBy
        }, [reference.WorkspaceId, id], cancellationToken).ConfigureAwait(false);
        return id;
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
        new(row.WorkspaceId, row.Id, row.ProviderConnectionId, row.ExternalId, row.Title)
        {
            Origin = row is
            {
                Provider: { } provider, ServiceUrl: { } serviceUrl, DisplayKey: { } displayKey, Url: { } url, Organization: { } organization,
                RecordedAtUtc: { } recordedAtUtc
            }
                ? new(provider, serviceUrl, displayKey, url, organization, recordedAtUtc, row.RecordedBy)
                : null
        };
}
