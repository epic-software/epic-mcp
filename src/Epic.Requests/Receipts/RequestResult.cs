namespace Epic.Requests;

/// <summary>
/// Names one thing that a request made or changed.
/// </summary>
/// <param name="Kind">What happened to it, such as <c>created</c> or <c>revised</c>.</param>
/// <param name="Address">Address of the thing, which a caller reads it by.</param>
/// <param name="PreviousRevision">The revision it had before, or <see langword="null"/> when it has no revisions or is new.</param>
/// <param name="Revision">The revision it has now, or <see langword="null"/> when it has no revisions.</param>
public sealed record RequestEffect(string Kind, string Address, string? PreviousRevision = null, string? Revision = null)
{
    /// <summary>
    /// Distinguishes a child with no address of its own from other children at the same address.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// Gets why a thing was left as it is, for an effect that names a thing the request did not change, or why it is
    /// not known whether the request changed it. Otherwise <see langword="null"/>.
    /// </summary>
    public string? Reason { get; init; }
}

/// <summary>
/// What the handler of a request type answers after its one operation: the request was applied, it was accepted
/// as an operation that finishes later, or it was refused.
/// </summary>
/// <remarks>
/// A handler returns a refusal for what its operation can tell apart, such as a reused request ID or a name that is
/// taken. A failure that it cannot tell apart leaves the handler as an exception, and the classifier of the module
/// gives it a failure kind.
/// </remarks>
public closed record class RequestResult
{
    private RequestResult() { }

    /// <summary>
    /// The request is committed, by this call or by an earlier call with the same request ID and content.
    /// </summary>
    /// <param name="Effects">What the request made or changed. A repeat names the same effects as the first call.</param>
    /// <param name="Difference">One line that says what changed.</param>
    /// <param name="Repeated">True when an earlier call committed the request and this call changed nothing.</param>
    public sealed record Applied(IReadOnlyList<RequestEffect> Effects, string Difference, bool Repeated = false) : RequestResult
    {
        /// <summary>
        /// Gets what a caller would do now, in one sentence, or <see langword="null"/> for nothing.
        /// </summary>
        public string? Next { get; init; }
    }

    /// <summary>
    /// The request is stored and accepted, and an operation finishes it later. Only a request type that completes
    /// as an operation answers this.
    /// </summary>
    /// <param name="Operation">The operation that finishes the request, and its state now.</param>
    public sealed record Accepted(RequestOperation Operation) : RequestResult
    {
        /// <summary>
        /// Gets what a caller would do now, in one sentence, or <see langword="null"/> for nothing.
        /// </summary>
        public string? Next { get; init; }
    }

    /// <summary>
    /// The request is refused, and this call wrote nothing.
    /// </summary>
    /// <param name="Code">The reason, from the closed list.</param>
    /// <param name="Message">The reason in one or two sentences that the caller can act on.</param>
    public sealed record Refused(RequestCode Code, string Message) : RequestResult
    {
        /// <summary>
        /// Gets what the refusal settled: <see cref="RequestOutcome.Rejected"/>, or
        /// <see cref="RequestOutcome.NotCommitted"/> when the operation also ruled out an earlier commit of the request.
        /// </summary>
        public RequestOutcome Outcome { get; init; } = RequestOutcome.Rejected;

        /// <summary>
        /// Gets the field that the fault is in, as its path in the request such as <c>input.fileName</c>, for a refusal of
        /// the input or of a value in it that breaks a rule. Otherwise <see langword="null"/>.
        /// </summary>
        public string? Field { get; init; }

        /// <summary>
        /// Gets the current state where that helps the caller, such as the newest revision, or <see langword="null"/>.
        /// </summary>
        public IReadOnlyDictionary<string, string>? Current { get; init; }

        /// <summary>
        /// Gets what a caller would do now, in one sentence, or <see langword="null"/> for nothing.
        /// </summary>
        public string? Next { get; init; }

        /// <summary>
        /// Gets what a caller does after the refusal, in one fixed word, or <see langword="null"/> for the word of the
        /// code. A handler states it only where the word of the code would not fit <see cref="Next"/>.
        /// </summary>
        public RequestRetry? Retry { get; init; }

        /// <summary>
        /// Gets the exception behind the refusal, for local diagnostics only, or <see langword="null"/>. It is never written.
        /// </summary>
        public Exception? Cause { get; init; }
    }
}
