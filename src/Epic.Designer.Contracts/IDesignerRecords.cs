namespace Epic.Designer.Contracts;

/// <summary>
/// Stores Git sources as PCs resolved them and reads them as they were recorded, without asking a provider.
/// </summary>
public interface IDesignerSourceRecords
{
    /// <summary>
    /// Registers a resolved repository, or gives the registered source its current labels.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="source">The repository as a PC resolved it.</param>
    /// <param name="cancellationToken">Ends the write before its commit.</param>
    /// <returns>The stored source. The same repository of the same provider service is always the same source.</returns>
    Task<GitSourceDetail> RegisterAsync(Guid workspaceId, ResolvedGitSource source, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the registered sources of a workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>Every source, with the labels of its last registration.</returns>
    Task<GitSourceDetail[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one source and the latest recorded scan of a branch.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="sourceId">ID of the source.</param>
    /// <param name="refName">Fully qualified branch, or null to read no scan.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The source as it is stored.</returns>
    Task<RecordedGitSource> ReadAsync(Guid workspaceId, Guid sourceId, string? refName, CancellationToken cancellationToken);
}

/// <summary>
/// Stores complete assessments and reads them as they were recorded, without asking a provider.
/// </summary>
public interface IDesignerEvidenceRecords
{
    /// <summary>
    /// Appends one complete assessment.
    /// </summary>
    /// <param name="update">The assessment with what the PC read of every location.</param>
    /// <param name="author">
    /// The person who recorded it, or null when the storage behind this interface takes the person who signed in to it.
    /// </param>
    /// <param name="cancellationToken">Ends the write before its commit.</param>
    /// <returns>The recorded assessment.</returns>
    Task<ImplementationUpdateDetail> RecordAsync(CompleteImplementationUpdate update, string? author, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one assessment with its locations.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="updateId">ID of the assessment.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The assessment. A location whose text was left out has a null excerpt.</returns>
    Task<ImplementationUpdateDetail> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one page of the assessments of a step requirement in one source and branch, newest first.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="stepId">ID of the step.</param>
    /// <param name="requirementId">ID of the requirement.</param>
    /// <param name="sourceId">ID of the source.</param>
    /// <param name="refName">Fully qualified branch.</param>
    /// <param name="beforeSequence">Reads assessments older than this sequence, or null for the newest page.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The page.</returns>
    Task<ImplementationHistory> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        int? beforeSequence, CancellationToken cancellationToken);
}

/// <summary>
/// Stores links to work items as PCs resolved them and reads them as they were recorded, without asking a provider.
/// </summary>
/// <remarks>
/// A link states an end state and has no version: linking the same item again keeps one link and gives the reference
/// its latest title, and unlinking an item that is not linked changes nothing.
/// </remarks>
public interface IDesignerWorkItemRecords
{
    /// <summary>
    /// Reads the items that are linked to a scenario itself.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="domainId">ID of the domain.</param>
    /// <param name="scenarioId">ID of the scenario.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The links, each with the item as it was recorded at its last link.</returns>
    Task<WorkItemLinks> ReadScenarioAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken);

    /// <summary>
    /// Links a resolved item to a scenario.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="domainId">ID of the domain.</param>
    /// <param name="scenarioId">ID of the scenario.</param>
    /// <param name="item">The item as a PC resolved it.</param>
    /// <param name="cancellationToken">Ends the write before its commit.</param>
    /// <returns>ID of the reference that unlinks the item.</returns>
    Task<Guid> LinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, ResolvedWorkItem item, CancellationToken cancellationToken);

    /// <summary>
    /// Links a resolved item to a shared requirement.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="requirementId">ID of the requirement.</param>
    /// <param name="item">The item as a PC resolved it.</param>
    /// <param name="cancellationToken">Ends the write before its commit.</param>
    /// <returns>ID of the reference that unlinks the item.</returns>
    Task<Guid> LinkRequirementAsync(Guid workspaceId, string requirementId, ResolvedWorkItem item, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the link of a scenario.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="domainId">ID of the domain.</param>
    /// <param name="scenarioId">ID of the scenario.</param>
    /// <param name="referenceId">ID of the reference.</param>
    /// <param name="cancellationToken">Ends the write before its commit.</param>
    /// <returns>True when a link was removed, false when the item was not linked.</returns>
    Task<bool> UnlinkScenarioAsync(Guid workspaceId, string domainId, string scenarioId, Guid referenceId, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the link of a shared requirement.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="requirementId">ID of the requirement.</param>
    /// <param name="referenceId">ID of the reference.</param>
    /// <param name="cancellationToken">Ends the write before its commit.</param>
    /// <returns>True when a link was removed, false when the item was not linked.</returns>
    Task<bool> UnlinkRequirementAsync(Guid workspaceId, string requirementId, Guid referenceId, CancellationToken cancellationToken);
}
