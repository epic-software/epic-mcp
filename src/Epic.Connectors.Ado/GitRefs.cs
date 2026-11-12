namespace Epic.Connectors.Ado;

internal static class GitRefs
{
    private const string BranchPrefix = "refs/heads/";

    public static string BranchName(string refName) =>
        refName.StartsWith(BranchPrefix, StringComparison.Ordinal) ? refName[BranchPrefix.Length..] : refName;
}
