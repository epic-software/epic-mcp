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
public interface IDesignerScenarioCreationWriter : IDesignerScenarioCreationReader
{
    /// <summary>
    /// Reads the original result for the creation key in the selected workspace and domain.
    /// </summary>
    Task<ScenarioCreationReplay?> FindCreationAsync(Guid workspaceId, string domainId, Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the validated graph. A duplicate identity must fail the whole creation. It stages new records only
    /// and reads nothing.
    /// </summary>
    void Insert(Scenario scenario, IEnumerable<ProcessFlow> flows, IEnumerable<ProcessStep> steps, IEnumerable<StepRequirement> links);

    /// <summary>
    /// Retains the fingerprint and result that an exact retry can recover. It stages a new record only and reads nothing.
    /// </summary>
    void RecordCreation(Guid workspaceId, string domainId, Guid idempotencyKey, ScenarioCreationReplay replay);
}

/// <summary>
/// Keeps a committed receipt bound to one exact creation request.
/// </summary>
public sealed record ScenarioCreationReplay(string Fingerprint, ScenarioCreationReceipt Receipt);
