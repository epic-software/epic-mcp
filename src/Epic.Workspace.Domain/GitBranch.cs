namespace Epic.Workspace.Domain;

/// <summary>
/// Retains the last recorded tip and lifecycle of a repository branch.
/// </summary>
/// <remarks>Mutations require external synchronization. Terminal states preserve the last recorded tip and reject all further transitions.</remarks>
public sealed class GitBranch
{
    /// <summary>
    /// Creates an active branch under a repository with validated name and tip metadata.
    /// </summary>
    /// <param name="repositoryId">The owning repository identity supplied by its aggregate.</param>
    /// <param name="name">A nonblank exact branch name. Git ref syntax is not validated here.</param>
    /// <param name="tipSha">A full 40-character hexadecimal SHA-1, retained with its supplied case.</param>
    /// <param name="tipDate">The commit instant, normalized to UTC.</param>
    /// <exception cref="ArgumentException">The name is absent or the SHA-1 is invalid.</exception>
    internal GitBranch(Guid repositoryId, string name, string tipSha, DateTimeOffset tipDate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Id = Guid.NewGuid();
        GitRepositoryId = repositoryId;
        Name = name;
        UpdateTip(tipSha, tipDate);
    }

    /// <summary>
    /// Identifies the branch independently of its tip.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Identifies the repository that owns this branch.
    /// </summary>
    public Guid GitRepositoryId { get; }

    /// <summary>
    /// Preserves the exact Git branch name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Indicates whether the tip can still change.
    /// </summary>
    public BranchState State { get; private set; } = BranchState.Active;

    /// <summary>
    /// Derives the display category from the branch naming convention.
    /// </summary>
    public BranchKind Kind
    {
        get
        {
            if (Name.Equals("main", StringComparison.OrdinalIgnoreCase)
                || Name.Equals("master", StringComparison.OrdinalIgnoreCase))
            {
                return BranchKind.Main;
            }

            return Name.StartsWith("epic/", StringComparison.OrdinalIgnoreCase) ? BranchKind.Epic : BranchKind.Other;
        }
    }

    /// <summary>
    /// Identifies the tip commit by its full SHA-1.
    /// </summary>
    public string TipSha { get; private set; } = string.Empty;

    /// <summary>
    /// Stores the tip commit time in UTC for consistent comparison.
    /// </summary>
    public DateTimeOffset TipDateUtc { get; private set; }

    /// <summary>
    /// Records the new tip while the branch is active.
    /// </summary>
    /// <param name="tipSha">A full 40-character hexadecimal SHA-1, retained with its supplied case.</param>
    /// <param name="tipDate">The commit instant, normalized to UTC. Monotonic time is not required.</param>
    /// <exception cref="ArgumentException">The tip hash is null or is not a full hexadecimal SHA-1.</exception>
    /// <exception cref="InvalidOperationException">The branch is completed or abandoned.</exception>
    public void UpdateTip(string tipSha, DateTimeOffset tipDate)
    {
        EnsureActive();
        if (tipSha is null || tipSha.Length != 40 || !tipSha.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Use the full 40-character hexadecimal SHA-1.", nameof(tipSha));
        }

        TipSha = tipSha;
        TipDateUtc = tipDate.ToUniversalTime();
    }

    /// <summary>
    /// Retains the final tip after the branch merges.
    /// </summary>
    /// <exception cref="InvalidOperationException">The branch is already terminal, including a repeated completion.</exception>
    /// <remarks>Records a supplied lifecycle decision. Does not perform or verify a Git merge.</remarks>
    public void Complete()
    {
        EnsureActive();
        State = BranchState.Completed;
    }

    /// <summary>
    /// Retains the final tip when work ends without merging.
    /// </summary>
    /// <exception cref="InvalidOperationException">The branch is already terminal, including a repeated abandonment.</exception>
    public void Abandon()
    {
        EnsureActive();
        State = BranchState.Abandoned;
    }

    private void EnsureActive()
    {
        if (State != BranchState.Active)
        {
            throw new InvalidOperationException("Only an active branch can change.");
        }
    }
}

/// <summary>
/// Classifies branches for display using repository naming conventions.
/// </summary>
public enum BranchKind
{
    /// <summary>
    /// Identifies a branch named main or master.
    /// </summary>
    Main,

    /// <summary>
    /// Identifies an Epic branch by its prefix.
    /// </summary>
    Epic,

    /// <summary>
    /// Covers branch names outside the known conventions.
    /// </summary>
    Other
}
