using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Supplies admission checks shared across Designer use cases.
/// </summary>
internal static class DesignerRules
{
    /// <summary>
    /// Throws DesignerNotFoundException when the workspace ID is empty or the catalog returns none.
    /// </summary>
    internal static void RequireWorkspace(IWorkspaceCatalogQueryService catalog, Guid workspaceId, CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty || catalog.FindWorkspace(workspaceId, cancellationToken) is null)
        {
            throw new DesignerNotFoundException("The workspace is unavailable.");
        }
    }

    /// <summary>
    /// Returns the trimmed text, or throws DesignerValidationException naming the label when blank.
    /// </summary>
    internal static string Text(string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DesignerValidationException(label + " is required.");
        }

        return value.Trim();
    }

    /// <summary>
    /// Throws DesignerValidationException naming the label when the ID is empty.
    /// </summary>
    internal static void RequireId(Guid id, string label)
    {
        if (id == Guid.Empty)
        {
            throw new DesignerValidationException(label + " is required.");
        }
    }

    /// <summary>
    /// Throws DesignerNotFoundException when the workspace has no domain with the ID.
    /// </summary>
    internal static async Task RequireDomainAsync(IDesignerScenarioCatalogueReader reader, Guid workspaceId, string domainId,
        CancellationToken cancellationToken)
    {
        if (!await reader.DomainExistsAsync(workspaceId, domainId, cancellationToken).ConfigureAwait(false))
        {
            throw new DesignerNotFoundException("The domain is unavailable.");
        }
    }

    /// <summary>
    /// Throws DesignerConflictException when the expected version differs from the current one.
    /// </summary>
    internal static void RequireVersion(long? expected, long? actual)
    {
        if (expected != actual)
        {
            throw new DesignerConflictException("The model changed. Reload it before editing.");
        }
    }

    /// <summary>
    /// Runs a domain action, translating FlowConflictException and DefinitionConflictException to
    /// DesignerConflictException and DefinitionRuleException to DesignerValidationException.
    /// </summary>
    internal static T Validate<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception error) when (error is FlowConflictException or DefinitionConflictException)
        {
            throw new DesignerConflictException(error.Message);
        }
        catch (DefinitionRuleException error)
        {
            throw new DesignerValidationException(error.Message);
        }
    }

    /// <summary>
    /// Awaits a domain action that reads or stages through a port, translating FlowConflictException and
    /// DefinitionConflictException to DesignerConflictException and DefinitionRuleException to DesignerValidationException.
    /// </summary>
    internal static async Task<T> ValidateAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception error) when (error is FlowConflictException or DefinitionConflictException)
        {
            throw new DesignerConflictException(error.Message);
        }
        catch (DefinitionRuleException error)
        {
            throw new DesignerValidationException(error.Message);
        }
    }

    /// <summary>
    /// Returns the scenario, or throws DesignerNotFoundException when the domain lacks it.
    /// </summary>
    internal static async Task<Scenario> GetScenarioAsync(IDesignerHierarchyReader reader, Guid workspaceId, string domainId, string scenarioId,
        CancellationToken cancellationToken) =>
        await reader.ScenarioAsync(workspaceId, domainId, scenarioId, cancellationToken).ConfigureAwait(false)
        ?? throw new DesignerNotFoundException("The scenario is unavailable.");

    /// <summary>
    /// Throws DesignerConflictException when the caller's expected SHA-256 wording version
    /// differs from the version of the current wording.
    /// </summary>
    internal static void RequireWording(string expected, string wording)
    {
        if (!Requirement.MatchesVersion(wording, expected))
        {
            throw new DesignerConflictException("The reviewed wording changed. Reload it before continuing.");
        }
    }

    /// <summary>
    /// Returns the process step, or throws DesignerNotFoundException when the workspace lacks it.
    /// </summary>
    internal static async Task<ProcessStep> GetStepAsync(IDesignerStepLookup reader, Guid workspaceId, Guid stepId,
        CancellationToken cancellationToken) =>
        await reader.FindStepAsync(workspaceId, stepId, cancellationToken).ConfigureAwait(false)
        ?? throw new DesignerNotFoundException("The process step is unavailable.");

    /// <summary>
    /// Returns the requirement, or throws DesignerNotFoundException when the workspace lacks it.
    /// </summary>
    internal static async Task<Requirement> GetRequirementAsync(IDesignerRequirementLookup reader, Guid workspaceId, string requirementId,
        CancellationToken cancellationToken) =>
        await reader.RequirementAsync(workspaceId, requirementId, cancellationToken).ConfigureAwait(false)
        ?? throw new DesignerNotFoundException("The requirement is unavailable.");

    /// <summary>
    /// Throws DesignerConflictException when the process step is retired.
    /// </summary>
    internal static void RequireActive(ProcessStep step)
    {
        if (step.RetiredAtUtc is not null)
        {
            throw new DesignerConflictException("The process step is retired.", DesignerConflictReason.StepRetired);
        }
    }

    /// <summary>
    /// Returns the Git source, or throws DesignerNotFoundException when the workspace lacks it.
    /// </summary>
    internal static async Task<GitRepositorySource> GetSourceAsync(IDesignerSourceLookup reader, Guid workspaceId, Guid id,
        CancellationToken cancellationToken) =>
        await reader.SourceAsync(workspaceId, id, cancellationToken).ConfigureAwait(false)
        ?? throw new DesignerNotFoundException("The Git repository source is unavailable.");
}
