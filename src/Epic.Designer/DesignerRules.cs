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
    /// Runs a domain action, translating DefinitionConflictException to
    /// DesignerConflictException and DefinitionRuleException to DesignerValidationException.
    /// </summary>
    internal static T Validate<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception error) when (error is DefinitionConflictException)
        {
            throw new DesignerConflictException(error.Message);
        }
        catch (DefinitionRuleException error)
        {
            throw new DesignerValidationException(error.Message);
        }
    }

}
