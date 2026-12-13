namespace Epic.Requests;

/// <summary>
/// Names the reason a request was refused. A receipt carries it as text, so that a model reads it.
/// </summary>
/// <remarks>
/// The list is closed. Each code belongs to one step of the pipeline, to one failure kind and to one retry class,
/// and <see cref="RequestCodeExtensions"/> holds those tables. The failure kinds and their codes MOD101 to MOD107 stay as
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
