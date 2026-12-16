using Epic.Designer.Contracts;
using Epic.Designer.Data.EntityFramework.RowMappers;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework.Sessions;

/// <summary>
/// Reads the requirements and the scenario labels that a plan shows, synchronously, inside one operation context.
/// </summary>
/// <remarks>
/// A plan lends its transaction to this read, and a database that runs its commands synchronously serves it best
/// without awaits. So this session runs the queries of the other sessions itself, which keep the one definition of each
/// query. The caller decides on which connection and in which transaction the context reads, and that it tracks
/// nothing.
/// </remarks>
/// <param name="db">The operation-owned context.</param>
public sealed class DesignerPlanningSession(DbContext db)
{
    /// <summary>
    /// Reads the requirements of a workspace and, when asked and served, the scenarios of its domains, without their
    /// narratives.
    /// </summary>
    /// <param name="query">What the plan reads.</param>
    /// <param name="scenariosEnabled">Whether this installation has a scenario catalogue.</param>
    /// <param name="cancellationToken">Ends the read between rows.</param>
    /// <returns>The catalogue of the plan.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is <see langword="null"/>.</exception>
    public PlanningCatalogue Read(PlanningQuery query, bool scenariosEnabled, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        RequirementDetail[] details = [.. Requirements(query.WorkspaceId).Select(requirement =>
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
        return new(details, [.. Domains(query.WorkspaceId, query.DomainId).Select(domain =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new PlanningDomain(domain.Id, domain.Name, processes.ScenarioChoiceRows(query.WorkspaceId, domain.Id).ToArray());
        })]);
    }

    private Requirement[] Requirements(Guid workspaceId) =>
        new DesignerRequirementsSession(db).RequirementRows(workspaceId, null).ToArray().Select(DesignerRows.ToRequirement).ToArray();

    private DomainDefinition[] Domains(Guid workspaceId, string? domainId) =>
        new DesignerDefinitionsSession(db).DomainRows(workspaceId, domainId).AsEnumerable().Select(DesignerRows.ToDomain).ToArray();
}
