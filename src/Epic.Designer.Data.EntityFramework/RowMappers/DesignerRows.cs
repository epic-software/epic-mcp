using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Data.EntityFramework.StoredFormats;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework.RowMappers;

/// <summary>
/// Shares row mapping and tracked merges across workflow stores.
/// </summary>
internal static class DesignerRows
{
    /// <summary>
    /// Maps a domain row to its definition, including review status and version.
    /// </summary>
    internal static DomainDefinition ToDomain(DomainRow row) =>
        new(row.Id, row.WorkspaceId, row.Name, row.Purpose, row.Scope, row.Exclusions, row.Notes, row.ReviewStatus, row.Version);

    /// <summary>
    /// Maps a scenario row to a scenario, throwing JsonException when the stored narrative JSON
    /// is invalid or null.
    /// </summary>
    internal static Scenario ToScenario(ScenarioRow row) => new(row.WorkspaceId, row.DomainId, row.Id, row.Title,
        StoredScenarioNarrative.Read(row.Narrative), ToPlacement(row), row.ProcessFlowId, row.Version);

    /// <summary>
    /// Maps the placement columns of a scenario row, or returns null for a scenario without a placement.
    /// </summary>
    private static ScenarioPlacement? ToPlacement(ScenarioRow row) => row.Section is null
        ? null
        : new(row.Section, row.SectionGroup, row.SectionOrder ?? ScenarioPlacement.UnfiledSectionOrder, row.Position ?? 0, row.IsGroupOverview);

    /// <summary>
    /// Maps a flow row to a process flow with its parent, position and structure version.
    /// </summary>
    internal static ProcessFlow ToFlow(FlowRow row) =>
        new(row.WorkspaceId, row.DomainId, row.Id, row.Name, row.ParentFlowId, row.Position, row.StructureVersion);

    /// <summary>
    /// Maps a step row to a process step, including when it was retired.
    /// </summary>
    internal static ProcessStep ToStep(StepRow row) =>
        new(row.WorkspaceId, row.DomainId, row.Id, row.ProcessFlowId, row.Label, row.Description, row.Position, row.RetiredAtUtc);

    /// <summary>
    /// Resolves a retained step by its workspace key.
    /// </summary>
    internal static async Task<ProcessStep?> FindStepAsync(DbContext db, Guid workspaceId, Guid stepId, CancellationToken cancellationToken) =>
        await db.Set<StepRow>().FindAsync([workspaceId, stepId], cancellationToken).ConfigureAwait(false) is { } row ? ToStep(row) : null;

    /// <summary>
    /// Maps a step requirement row to a step requirement link, including when it was unlinked.
    /// </summary>
    internal static StepRequirement ToLink(StepRequirementRow row) => new(row.WorkspaceId, row.StepId, row.RequirementId, row.UnlinkedAtUtc);

    /// <summary>
    /// Maps a requirement row to a requirement with its ID and description.
    /// </summary>
    internal static Requirement ToRequirement(RequirementRow row) => new(row.Id, row.Description);

    /// <summary>
    /// Maps a Git source row to a Git repository source with its provider and repository identity.
    /// </summary>
    internal static GitRepositorySource ToSource(GitSourceRow row) => new(row.Id, row.WorkspaceId, row.ProviderConnectionId,
        row.Provider, row.ProviderOrganization, row.NativeRepositoryId, row.RepositoryLocator, row.RepositoryName)
    {
        ServiceUrl = row.ServiceUrl,
        RecordedAtUtc = row.RecordedAtUtc,
        RecordedBy = row.RecordedBy
    };

    /// <summary>
    /// Updates one tracked row or adds it when the key is new.
    /// </summary>
    internal static async Task PutAsync<T>(DbContext db, T row, object[] key, CancellationToken cancellationToken) where T : class
    {
        if (await db.Set<T>().FindAsync(key, cancellationToken).ConfigureAwait(false) is T current)
        {
            db.Entry(current).CurrentValues.SetValues(row);
            return;
        }

        db.Add(row);
    }
}
