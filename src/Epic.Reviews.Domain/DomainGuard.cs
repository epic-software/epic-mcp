namespace Epic.Reviews.Domain;

/// <summary>
/// Shares structural checks without assigning unresolved business policy.
/// </summary>
internal static class DomainGuard
{
    /// <summary>
    /// Retains required authored text exactly.
    /// </summary>
    /// <param name="value">Required opaque text, retained exactly.</param>
    /// <param name="parameter">Caller parameter name for diagnostics.</param>
    /// <returns>The original text.</returns>
    /// <exception cref="ReviewRuleException">Text is null, empty or whitespace.</exception>
    internal static string Text(string value, string parameter) =>
        !string.IsNullOrWhiteSpace(value) ? value : throw new ReviewRuleException("Supply nonblank text.", parameter);

    /// <summary>
    /// Prevents a transition from preceding the state on which it depends.
    /// </summary>
    /// <param name="value">Proposed transition time.</param>
    /// <param name="previous">Earlier state time; equality by instant is allowed.</param>
    /// <param name="parameter">Caller parameter name for diagnostics.</param>
    /// <exception cref="ArgumentOutOfRangeException">The transition predates its basis.</exception>
    internal static void Chronology(DateTimeOffset value, DateTimeOffset previous, string parameter)
    {
        if (value < previous)
        {
            throw new ArgumentOutOfRangeException(parameter, "A transition cannot precede its previous state.");
        }
    }

    /// <summary>
    /// Prevents revision pointers from crossing repository scope.
    /// </summary>
    /// <param name="expected">Original admitted repository scope.</param>
    /// <param name="actual">Proposed revision scope.</param>
    /// <exception cref="ReviewRuleException">The scopes differ.</exception>
    internal static void SameRepository(RepositoryAdmissionScope expected, RepositoryAdmissionScope actual)
    {
        if (expected != actual)
        {
            throw new ReviewRuleException("Content revisions must belong to the same repository scope.");
        }
    }
}
