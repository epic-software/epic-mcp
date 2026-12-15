namespace Epic.Designer.Contracts;

/// <summary>
/// Lets modules that use shared wording check its availability without starting the Designer module.
/// </summary>
public delegate ValueTask VerifyRequirementCatalogue(CancellationToken cancellationToken);

/// <summary>
/// Publishes workspace wording to planning without requiring an artificial scenario or process step.
/// </summary>
public interface IRequirementCatalogue
{
    /// <summary>
    /// Exposes the same IDs and wording versions that a process step adopts.
    /// </summary>
    RequirementDetail[] ListRequirements(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a requirement or reuses the exact wording. Changes require the last read version.
    /// </summary>
    RequirementDetail SaveRequirement(Guid workspaceId, string id, string description, string? expectedVersion, CancellationToken cancellationToken);
}
