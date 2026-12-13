using Epic.Mcp;

namespace Epic.Requests;

/// <summary>
/// Extends <see cref="ModuleFailure"/> with the refusal code of a failure that reached the pipeline as a classified
/// exception.
/// </summary>
internal static class ModuleFailureExtensions
{
    /// <summary>
    /// Gets the code of a failure that reached the pipeline as a classified exception and not as a refusal of a handler.
    /// </summary>
    /// <remarks>
    /// A conflict that arrives this way is a name or a key that is taken. A handler that can tell a moved head or a
    /// reused request ID returns that refusal itself, with its own code.
    /// </remarks>
    /// <param name="failure">The failure kind that the classifier of the module gave.</param>
    /// <returns>The code.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="failure"/> is not a known failure kind.</exception>
    internal static RequestCode ToRequestCode(this ModuleFailure failure) => failure switch
    {
        ModuleFailure.Forbidden => RequestCode.NotAllowed,
        ModuleFailure.Throttled => RequestCode.BudgetSpent,
        ModuleFailure.Validation => RequestCode.RuleViolated,
        ModuleFailure.NotFound => RequestCode.NotFound,
        ModuleFailure.Conflict => RequestCode.AlreadyExists,
        ModuleFailure.Unavailable => RequestCode.StorageUnavailable,
        ModuleFailure.OutcomeUnknown => RequestCode.OutcomeUnknown,
        _ => throw new ArgumentOutOfRangeException(nameof(failure))
    };
}
