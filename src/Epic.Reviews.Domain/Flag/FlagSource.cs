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
    public FlagHostedRepository? HostedRepository { get; private init; }

    /// <summary>
    /// Creates a local source for the reviewed commit before any hosted observation is attached.
    /// </summary>
    public FlagSource(string? branch, string commit) : this(branch, commit, hostedRepository: null)
    {
    }

    /// <summary>
    /// Creates source context with the hosted observation retained at registration when one exists.
    /// </summary>
    /// <param name="branch">The branch where the concern was found, or null when unknown.</param>
    /// <param name="commit">The commit identifier captured during review.</param>
    /// <param name="hostedRepository">The verified repository observation, when available at raising.</param>
    public FlagSource(string? branch, string commit, FlagHostedRepository? hostedRepository)
    {
        if (branch is not null && (string.IsNullOrWhiteSpace(branch) || branch == "HEAD"))
        {
            throw new ReviewRuleException("Supply the Git branch under review or omit it when unknown.", nameof(branch));
        }

        // A full object name is a 40-digit SHA-1 or a 64-digit SHA-256 in hexadecimal.
        if (commit is not { Length: 40 or 64 } || !commit.All(char.IsAsciiHexDigit))
        {
            throw new ReviewRuleException("Supply the full Git commit SHA under review.", nameof(commit));
        }

        Branch = branch;
        Commit = commit.ToLowerInvariant();
        HostedRepository = hostedRepository;
    }

    /// <summary>
    /// Preserves the validated branch and SHA when the aggregate attaches the verified repository.
    /// </summary>
    internal FlagSource WithHostedRepository(FlagHostedRepository repository) => this with { HostedRepository = repository };
}
