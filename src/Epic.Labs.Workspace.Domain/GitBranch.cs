namespace Epic.Labs.Workspace.Domain;

/// <summary>
/// Retains the last recorded tip and lifecycle of a repository branch.
/// </summary>
public sealed class GitBranch
{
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
    public void UpdateTip(string tipSha, DateTimeOffset tipDate)
    {
        EnsureActive();
        if (tipSha is null || tipSha.Length != 40 || !tipSha.All(Uri.IsHexDigit))
            throw new ArgumentException("Use the full 40-character hexadecimal SHA-1.", nameof(tipSha));

        TipSha = tipSha;
        TipDateUtc = tipDate.ToUniversalTime();
    }

    /// <summary>
    /// Retains the final tip after the branch merges.
    /// </summary>
    public void Complete()
    {
        EnsureActive();
        State = BranchState.Completed;
    }

    /// <summary>
    /// Retains the final tip when work ends without merging.
    /// </summary>
    public void Abandon()
    {
        EnsureActive();
        State = BranchState.Abandoned;
    }

    private void EnsureActive()
    {
        if (State != BranchState.Active)
            throw new InvalidOperationException("Only an active branch can change.");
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
