using System.Data.Common;
using Epic.Designer.Contracts;
using Epic.Designer.Data.EntityFramework.Sessions;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Reads the Designer projection on the plan's connection. A separate read lease could see a newer wording version.
/// </summary>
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
        Requirement[] requirements = new DesignerRequirementsSession(db).Requirements(query.WorkspaceId);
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
        var definitions = new DesignerDefinitionsSession(db);
        return new(details, [.. definitions.Domains(query.WorkspaceId, query.DomainId).Select(domain =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new PlanningDomain(domain.Id, domain.Name, processes.ScenarioChoices(query.WorkspaceId, domain.Id));
        })]);
    }
}
