using Epic.Designer.Data.Sql.Rows;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Joins associations within their workspace and retains reference identities across edits.
/// </summary>
internal sealed class DesignerWorkItemSession(DesignerDbContext db) : IDesignerWorkItemWriter
{
    /// <inheritdoc />
    public bool ScenarioExists(Guid workspaceId, string domainId, string scenarioId) => db.Set<ScenarioRow>()
        .Any(row => row.WorkspaceId == workspaceId && row.DomainId == domainId && row.Id == scenarioId);

    /// <inheritdoc />
    public bool RequirementExists(Guid workspaceId, string requirementId) => db.Set<RequirementRow>()
        .Any(row => row.WorkspaceId == workspaceId && row.Id == requirementId);

    /// <inheritdoc />
    public WorkItemReference[] ScenarioWorkItems(Guid workspaceId, string domainId, string scenarioId)
    {
        IQueryable<WorkItemReferenceRow> rows =
            from link in db.Set<ScenarioWorkItemRow>()
            join reference in db.Set<WorkItemReferenceRow>()
                on new { link.WorkspaceId, Id = link.WorkItemReferenceId } equals new { reference.WorkspaceId, reference.Id }
            where link.WorkspaceId == workspaceId && link.DomainId == domainId && link.ScenarioId == scenarioId
            orderby reference.Id
            select reference;
        return rows.AsEnumerable().Select(Map).ToArray();
    }

    /// <inheritdoc />
    public (string RequirementId, WorkItemReference Reference)[] RequirementWorkItems(Guid workspaceId, string[] requirementIds)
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
        return rows.AsEnumerable().Select(row => (row.RequirementId, Map(row.Reference))).ToArray();
    }

    /// <inheritdoc />
    public Guid SaveReference(Guid workspaceId, Guid providerConnectionId, string externalId, string title)
    {
        DesignerProviderMembership.Require(db, workspaceId, providerConnectionId);
        WorkItemReferenceRow? existing = db.Set<WorkItemReferenceRow>().SingleOrDefault(row => row.WorkspaceId == workspaceId
            && row.ProviderConnectionId == providerConnectionId && row.ExternalId == externalId);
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
    public void Link(ScenarioWorkItemLink link) => AddIfMissing(
        new ScenarioWorkItemRow
        {
            WorkspaceId = link.WorkspaceId,
            DomainId = link.DomainId,
            ScenarioId = link.ScenarioId,
            WorkItemReferenceId = link.WorkItemReferenceId
        },
        link.WorkspaceId, link.DomainId, link.ScenarioId, link.WorkItemReferenceId);

    /// <inheritdoc />
    public void Link(RequirementWorkItemLink link) => AddIfMissing(
        new RequirementWorkItemRow
        {
            WorkspaceId = link.WorkspaceId,
            RequirementId = link.RequirementId,
            WorkItemReferenceId = link.WorkItemReferenceId
        },
        link.WorkspaceId, link.RequirementId, link.WorkItemReferenceId);

    /// <inheritdoc />
    public void Unlink(ScenarioWorkItemLink link) =>
        Remove<ScenarioWorkItemRow>(link.WorkspaceId, link.DomainId, link.ScenarioId, link.WorkItemReferenceId);

    /// <inheritdoc />
    public void Unlink(RequirementWorkItemLink link) =>
        Remove<RequirementWorkItemRow>(link.WorkspaceId, link.RequirementId, link.WorkItemReferenceId);

    private void AddIfMissing<T>(T row, params object[] key) where T : class
    {
        if (db.Set<T>().Find(key) is null)
        {
            db.Add(row);
        }
    }

    private void Remove<T>(params object[] key) where T : class
    {
        if (db.Set<T>().Find(key) is { } row)
        {
            db.Remove(row);
        }
    }

    private static WorkItemReference Map(WorkItemReferenceRow row) =>
        new(row.WorkspaceId, row.Id, row.ProviderConnectionId, row.ExternalId, row.Title);
}
