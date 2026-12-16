using System.Data.Common;
using Epic.Designer.Contracts;
using Epic.Designer.Data.EntityFramework.RowMappers;
using Epic.Designer.Data.EntityFramework.Sessions;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Reads the Designer projection on the plan's connection. A separate read lease could see a newer wording version.
/// </summary>
/// <remarks>
/// The plan lends its transaction to a synchronous read, and SQLite runs its commands synchronously. So this reader runs
/// the queries of the sessions itself, without their awaits. The sessions keep the one definition of each query.
/// </remarks>
internal sealed class DesignerPlanningReader(IDbContextFactory<DesignerDbContext> factory, bool scenariosEnabled)
{
    /// <summary>
    /// Borrows the active transaction without taking ownership of its lifetime or loading scenario narratives.
    /// </summary>
    internal PlanningCatalogue Read(DbTransaction transaction, PlanningQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using DesignerDbContext db = factory.CreateDbContext();
        db.Database.SetDbConnection(transaction.Connection!, contextOwnsConnection: false);
        db.Database.UseTransaction(transaction);
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        Requirement[] requirements = Requirements(db, query.WorkspaceId);
        RequirementDetail[] details = [.. requirements.Select(requirement =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new RequirementDetail(requirement.Id, requirement.Description, Requirement.VersionOf(requirement.Description));
        })];
        if (!scenariosEnabled)
        {
            return new(details);
        }

        if (!query.IncludeScenarios)
        {
            return new(details, []);
        }

        var processes = new DesignerProcessesSession(db);
        return new(details, [.. Domains(db, query.WorkspaceId, query.DomainId).Select(domain =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new PlanningDomain(domain.Id, domain.Name, processes.ScenarioChoiceRows(query.WorkspaceId, domain.Id).ToArray());
        })]);
    }

    private static Requirement[] Requirements(DesignerDbContext db, Guid workspaceId) =>
        new DesignerRequirementsSession(db).RequirementRows(workspaceId, null).ToArray().Select(DesignerRows.ToRequirement).ToArray();

    private static DomainDefinition[] Domains(DesignerDbContext db, Guid workspaceId, string? domainId) =>
        new DesignerDefinitionsSession(db).DomainRows(workspaceId, domainId).AsEnumerable().Select(DesignerRows.ToDomain).ToArray();
}
