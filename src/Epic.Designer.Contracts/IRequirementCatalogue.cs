namespace Epic.Designer.Contracts;

/// <summary>
/// Lets modules that use shared wording check its availability without starting the Designer module.
/// </summary>
public delegate ValueTask VerifyRequirementCatalogue(CancellationToken cancellationToken);

/// <summary>
/// Limits admission to the inputs needed for the proposed edit.
/// </summary>
public sealed record PlanningQuery(Guid WorkspaceId, bool IncludeScenarios, string? DomainId = null);

/// <summary>
/// A null domain list means this installation has no scenario catalogue.
/// </summary>
public sealed record PlanningCatalogue(RequirementDetail[] Requirements, PlanningDomain[]? Domains = null);

/// <summary>
/// Supplies scenario labels without loading their narratives or process steps.
/// </summary>
public sealed record PlanningDomain(string Id, string Name, ScenarioReference[] Scenarios);

/// <summary>
/// Owns standalone wording writes. Review inputs belong to the plan's transaction.
/// </summary>
public interface IRequirementCatalogue
{
    /// <summary>
    /// Creates a requirement or reuses the exact wording. Changes require the last read version.
    /// </summary>
    Task<RequirementDetail> SaveRequirementAsync(Guid workspaceId, string id, string description, string? expectedVersion, CancellationToken cancellationToken);
}
