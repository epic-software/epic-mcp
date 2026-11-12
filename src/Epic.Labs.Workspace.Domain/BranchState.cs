namespace Epic.Labs.Workspace.Domain;

/// <summary>
/// Records whether a repository branch is active or retained for history.
/// </summary>
public enum BranchState
{
    /// <summary>
    /// Accepts new tip metadata while work continues.
    /// </summary>
    Active = 0,

    /// <summary>
    /// Preserves the final tip after a merge.
    /// </summary>
    Completed = 1,

    /// <summary>
    /// Preserves the final tip when work ends without a merge.
    /// </summary>
    Abandoned = 2
}
