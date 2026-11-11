namespace Epic.Domain.Reviews.PullRequest;

/// <summary>
/// Keeps provider identities valid without depending on a review module.
/// </summary>
internal static class PullRequestGuard
{
    /// <summary>
    /// Retains provider text exactly because rewriting it could change identity.
    /// </summary>
    internal static string Text(string value, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        return value;
    }
}
