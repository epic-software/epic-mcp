namespace Epic.Reviews.Domain.Flag;

/// <summary>
/// Pins a <see cref="Flag"/> to the commit under review independently of later evidence edits.
/// </summary>
public sealed record FlagSource
{
    /// <summary>
    /// Preserves the branch used during the review when known.
    /// </summary>
    public string? Branch { get; }

    /// <summary>
    /// Identifies the exact commit under review.
    /// </summary>
    public string Commit { get; }

    /// <summary>
    /// Retains the hosted repository that was verified for this commit when the Flag was raised.
    /// </summary>
    public FlagHostedRepository? HostedRepository { get; }

    /// <summary>
    /// Requires source context before a new Flag can be raised.
    /// </summary>
    /// <param name="branch">The branch where the concern was found, or null when unknown.</param>
    /// <param name="commit">The commit identifier captured during review.</param>
    /// <param name="hostedRepository">The verified repository observation, when available at raising.</param>
    public FlagSource(string? branch, string commit, FlagHostedRepository? hostedRepository = null)
    {
        if (branch is not null && (string.IsNullOrWhiteSpace(branch) || branch == "HEAD"))
        {
            throw new ArgumentException("Supply the Git branch under review or omit it when unknown.", nameof(branch));
        }

        if (commit is not { Length: 40 or 64 } || !commit.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Supply the full Git commit SHA under review.", nameof(commit));
        }

        Branch = branch;
        Commit = commit.ToLowerInvariant();
        HostedRepository = hostedRepository;
    }
}
