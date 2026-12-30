namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Admits the name of a branch that a provider states or a caller asks for, by the rules Git has for a reference.
/// </summary>
internal static class GitBranchName
{
    /// <summary>
    /// The start of every fully qualified branch.
    /// </summary>
    internal const string Prefix = "refs/heads/";

    /// <summary>
    /// Tells whether a fully qualified branch is one Git can hold: below <see cref="Prefix"/>, without an
    /// empty or hidden component, a parent component or a lock suffix, without a character Git refuses, and
    /// without half of a surrogate pair, which no encoding of the name can hold.
    /// </summary>
    /// <remarks>
    /// A name that passes cannot leave the branches of its repository when a later read puts it in a route.
    /// </remarks>
    internal static bool IsValid(string refName) =>
        refName.StartsWith(Prefix, StringComparison.Ordinal)
        && !refName.Contains("..", StringComparison.Ordinal)
        && !refName.Contains("@{", StringComparison.Ordinal)
        && !refName.EndsWith('.', StringComparison.Ordinal)
        && !refName.Any(character => character is < ' ' or '\u007f' or ' ' or '\\' or '~' or '^' or ':' or '?' or '*' or '[')
        && refName[Prefix.Length..].Split('/').All(component => component.Length > 0 && component[0] != '.'
            && !component.EndsWith(".lock", StringComparison.Ordinal))
        && IsWellFormed(refName);

    private static bool IsWellFormed(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            if (!char.IsSurrogate(text[index]))
            {
                continue;
            }

            if (!char.IsSurrogatePair(text, index))
            {
                return false;
            }

            index++;
        }

        return true;
    }
}
