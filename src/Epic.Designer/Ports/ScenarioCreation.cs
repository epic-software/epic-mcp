using Epic.Designer.Contracts;
using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Provides the retained state required to validate a scenario creation.
/// </summary>
public interface IDesignerScenarioCreationReader : IDesignerScenarioCatalogueReader, IDesignerRequirementLookup
{
}

/// <summary>
/// Persists the scenario, its complete structure and the retry receipt in the same write.
/// </summary>
public interface IDesignerScenarioCreationWriter : IDesignerScenarioCreationReader, IDesignerScenarioStructureWriter
{
    /// <summary>
    /// Reads the original result for the creation key in the selected workspace and domain.
    /// </summary>
    ScenarioCreationReplay? FindCreation(Guid workspaceId, string domainId, Guid idempotencyKey);

    /// <summary>
    /// Stores applicability for a step created by this command.
    /// </summary>
    void Save(StepRequirement value);

    /// <summary>
    /// Retains the fingerprint and result that an exact retry can recover.
    /// </summary>
    void RecordCreation(Guid workspaceId, string domainId, Guid idempotencyKey, ScenarioCreationReplay replay);
}

/// <summary>
/// Keeps a committed receipt bound to one exact creation request.
/// </summary>
public sealed record ScenarioCreationReplay(string Fingerprint, ScenarioCreationReceipt Receipt);
