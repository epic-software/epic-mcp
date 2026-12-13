using Epic.Mcp;

namespace Epic.Requests;

/// <summary>
/// Extends <see cref="RequestCode"/> with the tables of the refusal codes: the name a receipt carries, the failure
/// kind of each code and its retry class.
/// </summary>
public static class RequestCodeExtensions
{
    /// <summary>
    /// Gets the name of a code as a receipt and a log line carry it.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <returns>The name in lower snake case, such as <c>request_id_reused</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="code"/> is not a member of the list.</exception>
    public static string Name(this RequestCode code) => code switch
    {
        RequestCode.InvalidArguments => "invalid_arguments",
        RequestCode.UnknownType => "unknown_type",
        RequestCode.UnsupportedVersion => "unsupported_version",
        RequestCode.ContractRetired => "contract_retired",
        RequestCode.InvalidTarget => "invalid_target",
        RequestCode.NotAllowed => "not_allowed",
        RequestCode.BudgetSpent => "budget_spent",
        RequestCode.InvalidInput => "invalid_input",
        RequestCode.Declined => "declined",
        RequestCode.CannotAsk => "cannot_ask",
        RequestCode.RuleViolated => "rule_violated",
        RequestCode.NotFound => "not_found",
        RequestCode.HeadChanged => "head_changed",
        RequestCode.AlreadyExists => "already_exists",
        RequestCode.RequestIdReused => "request_id_reused",
        RequestCode.StorageUnavailable => "storage_unavailable",
        RequestCode.OutcomeUnknown => "outcome_unknown",
        _ => throw new ArgumentOutOfRangeException(nameof(code))
    };

    /// <summary>
    /// Gets the failure kind of a code, which selects the stable module code for a view and for the log.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <returns>The failure kind.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="code"/> is not a member of the list.</exception>
    public static ModuleFailure Failure(this RequestCode code) => code switch
    {
        RequestCode.InvalidArguments or RequestCode.UnknownType or RequestCode.UnsupportedVersion or RequestCode.ContractRetired
            or RequestCode.InvalidTarget or RequestCode.InvalidInput or RequestCode.RuleViolated => ModuleFailure.Validation,
        RequestCode.NotAllowed or RequestCode.Declined or RequestCode.CannotAsk => ModuleFailure.Forbidden,
        RequestCode.BudgetSpent => ModuleFailure.Throttled,
        RequestCode.NotFound => ModuleFailure.NotFound,
        RequestCode.HeadChanged or RequestCode.AlreadyExists or RequestCode.RequestIdReused => ModuleFailure.Conflict,
        RequestCode.StorageUnavailable => ModuleFailure.Unavailable,
        RequestCode.OutcomeUnknown => ModuleFailure.OutcomeUnknown,
        _ => throw new ArgumentOutOfRangeException(nameof(code))
    };

    /// <summary>
    /// Gets the retry class of a code: what a caller does after a refusal with it.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <returns>The one retry class of the code.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="code"/> is not a member of the list.</exception>
    public static RequestRetry Retry(this RequestCode code) => code switch
    {
        RequestCode.InvalidArguments or RequestCode.UnknownType or RequestCode.UnsupportedVersion or RequestCode.ContractRetired
            or RequestCode.InvalidTarget or RequestCode.InvalidInput or RequestCode.RuleViolated
            or RequestCode.RequestIdReused => RequestRetry.FixRequest,
        RequestCode.NotAllowed => RequestRetry.AfterPermission,
        RequestCode.BudgetSpent or RequestCode.StorageUnavailable => RequestRetry.Wait,
        RequestCode.Declined or RequestCode.CannotAsk => RequestRetry.NoRetry,
        RequestCode.NotFound or RequestCode.HeadChanged or RequestCode.AlreadyExists => RequestRetry.Refresh,
        RequestCode.OutcomeUnknown => RequestRetry.SameRequest,
        _ => throw new ArgumentOutOfRangeException(nameof(code))
    };
}
