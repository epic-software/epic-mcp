using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Decides a folder change against facts gathered in the transaction that will store it.
/// </summary>
public static class WorkspaceFolderPolicy
{
    /// <summary>
    /// Admits creation, relocation and clearing through one rule. Layout preparation runs only after catalog admission.
    /// </summary>
    public static WorkspaceFolderSaveOutcome Evaluate(string? currentFolder, WorkspaceLayout? requested, bool hasManagedCheckout,
        bool hasCheckoutWork, Func<WorkspaceLayout, bool> prepareLayout)
    {
        if (hasCheckoutWork && !string.Equals(currentFolder, requested?.Folder, WorkspaceLayout.NameComparison))
        {
            return WorkspaceFolderSaveOutcome.CheckoutWorkPending;
        }

        if (requested is null)
        {
            return hasManagedCheckout ? WorkspaceFolderSaveOutcome.ManagedCheckouts : WorkspaceFolderSaveOutcome.Saved;
        }

        return prepareLayout(requested) ? WorkspaceFolderSaveOutcome.Saved : WorkspaceFolderSaveOutcome.FolderUnavailable;
    }

    /// <summary>
    /// Reports the same actionable refusal to registration and Settings.
    /// </summary>
    public static void RequireSaved(WorkspaceFolderSaveOutcome outcome)
    {
        if (outcome != WorkspaceFolderSaveOutcome.Saved)
        {
            throw new WorkspaceSetupException(outcome switch
            {
                WorkspaceFolderSaveOutcome.ManagedCheckouts =>
                    "This workspace has repositories in its folder. Delete them, or save the folder's new place, before you clear the folder.",
                WorkspaceFolderSaveOutcome.CheckoutWorkPending =>
                    "Finish active checkout work and recover or abandon pending operations before changing the workspace folder.",
                WorkspaceFolderSaveOutcome.FolderUnavailable => "This folder overlaps the folder of another workspace or is unavailable.",
                WorkspaceFolderSaveOutcome.WorkspaceUnavailable => "This workspace is not available on this Epic host.",
                _ => throw new ArgumentOutOfRangeException(nameof(outcome))
            });
        }
    }
}

/// <summary>
/// Gives the reason a serialized folder write did or did not commit.
/// </summary>
public enum WorkspaceFolderSaveOutcome
{
    /// <summary>The selected layout was stored with the workspace.</summary>
    Saved,

    /// <summary>The workspace was absent or outside the host's scope.</summary>
    WorkspaceUnavailable,

    /// <summary>The folder overlaps another claim or could not be prepared.</summary>
    FolderUnavailable,

    /// <summary>A managed checkout still needs the workspace layout.</summary>
    ManagedCheckouts,

    /// <summary>An active lease or unfinished checkout recovery holds the layout.</summary>
    CheckoutWorkPending
}
