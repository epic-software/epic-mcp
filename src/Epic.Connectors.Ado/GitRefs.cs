namespace Epic.Connectors.Ado;

/// <summary>
/// Reads Git ref names.
/// </summary>
internal static class GitRefs
{
    private const string BranchPrefix = "refs/heads/";

    /// <summary>
    /// Returns the branch name of a ref below <c>refs/heads/</c>, and any other ref as it is.
    /// </summary>
    internal static string BranchName(string refName) =>
        refName.StartsWith(BranchPrefix, StringComparison.Ordinal) ? refName[BranchPrefix.Length..] : refName;
}
