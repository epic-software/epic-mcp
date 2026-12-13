using Epic.Mcp;

namespace Epic.Requests;

/// <summary>
/// Names the reason a request was refused. A receipt carries it as text, so that a model reads it.
/// </summary>
/// <remarks>
/// The list is closed. Each code belongs to one step of the pipeline, to one failure kind and to one retry class,
/// and <see cref="RequestCodes"/> holds those tables. The failure kinds and their codes MOD101 to MOD107 stay as
/// they are, for a view and for the log.
/// </remarks>
public enum RequestCode
{
    /// <summary>
    /// Step 2. The call is not a request: a field of the envelope is missing or has the wrong JSON type. The tool
    /// boundary refuses such a call before it reaches the pipeline.
    /// </summary>
    InvalidArguments,

    /// <summary>
    /// Step 3. This installation has no request type with that name.
    /// </summary>
    UnknownType,

    /// <summary>
    /// Step 3. This installation has the request type, and not in that version.
    /// </summary>
    UnsupportedVersion,

    /// <summary>
    /// Step 3. This installation served the request type in that version once and has retired it. The receipt
    /// names the address of the contract that follows it.
    /// </summary>
    ContractRetired,

    /// <summary>
    /// Step 3. The target is not the address of the kind of thing the request type acts on.
    /// </summary>
    InvalidTarget,

    /// <summary>
    /// Step 4. The caller lacks an action that the request type demands.
    /// </summary>
    NotAllowed,

    /// <summary>
    /// Step 4 or 7. The rate limit has no permit left for this request, or the budget of its effect is spent.
    /// </summary>
    BudgetSpent,

    /// <summary>
    /// Step 5. The preconditions or the input break the contract of the request type.
    /// </summary>
    InvalidInput,

    /// <summary>
    /// Step 6. The person was asked and said no.
    /// </summary>
    Declined,

    /// <summary>
    /// Step 6. The request needs the person's yes, and the client cannot ask.
    /// </summary>
    CannotAsk,

    /// <summary>
    /// Step 7. The request breaks a rule of the domain, such as a name that is too long.
    /// </summary>
    RuleViolated,

    /// <summary>
    /// Step 7. What the request addresses does not exist where the caller may look.
    /// </summary>
    NotFound,

    /// <summary>
    /// Step 7. The thing has a newer revision than the one the request names.
    /// </summary>
    HeadChanged,

    /// <summary>
    /// Step 7. Something with that name or key exists already.
    /// </summary>
    AlreadyExists,

    /// <summary>
    /// Step 7. The request ID was used before, for a request with other content.
    /// </summary>
    RequestIdReused,

    /// <summary>
    /// Step 7. The storage could not be reached or holds invalid data. Nothing was written.
    /// </summary>
    StorageUnavailable,

    /// <summary>
    /// Step 7. The request may or may not have committed. The caller sends it again with the same request ID.
    /// </summary>
    OutcomeUnknown
}

/// <summary>
/// Holds the tables of the refusal codes: the name a receipt carries, the failure kind of each code and its retry class.
/// </summary>
public static class RequestCodes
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
    internal static RequestCode Of(ModuleFailure failure) => failure switch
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
