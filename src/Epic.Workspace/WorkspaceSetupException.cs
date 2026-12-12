namespace Epic.Workspace;

/// <summary>
/// Reports setup failures without exposing storage or filesystem implementation details.
/// </summary>
public sealed class WorkspaceSetupException(string message, WorkspaceSetupFailure failure = WorkspaceSetupFailure.Validation) : Exception(message)
{
    /// <summary>
    /// Explains whether setup can renew the draft or should keep its existing identity.
    /// </summary>
    public WorkspaceSetupFailure Failure { get; } = failure;
}

/// <summary>
/// Distinguishes field validation from a reconciled setup identity.
/// </summary>
public enum WorkspaceSetupFailure
{
    /// <summary>
    /// The setup request is invalid.
    /// </summary>
    Validation,

    /// <summary>
    /// No registration exists and the draft cannot create one.
    /// </summary>
    DraftUnavailable,

    /// <summary>
    /// A registration already exists for a different request.
    /// </summary>
    DraftUsed
}
