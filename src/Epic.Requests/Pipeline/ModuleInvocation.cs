namespace Epic.Mcp;

/// <summary>
/// Carries one classified operation result to the transport that invoked it.
/// </summary>
public closed record class ModuleResult<T>
{
    private ModuleResult() { }

    /// <summary>
    /// Carries the module's response to a successful operation.
    /// </summary>
    /// <param name="Value">The module-owned value.</param>
    public sealed record Succeeded(T Value) : ModuleResult<T>;

    /// <summary>
    /// Carries a classified failure and keeps its cause available for server-side diagnostics.
    /// </summary>
    /// <param name="Failure">The safe failure details shared by transports.</param>
    /// <param name="Cause">The exception for local diagnostics only.</param>
    public sealed record Failed(ToolFailure Failure, Exception? Cause) : ModuleResult<T>;
}

/// <summary>
/// Authorizes an operation and settles its failure contract before a transport formats the result.
/// </summary>
/// <param name="deniedMessage">Text returned when a capability is denied, unless the classifier words the denial of that action.</param>
/// <param name="classify">
/// Classifies the exception types that the module exposes to callers. It is also asked for a
/// <see cref="CapabilityDeniedException"/>, which names its action, and may leave it to <paramref name="deniedMessage"/>.
/// </param>
public sealed class ModuleInvocation(string deniedMessage, Func<Exception, ModuleOperationFailure?> classify)
{
    /// <summary>
    /// Demands the declared capabilities and invokes the synchronous operation once.
    /// </summary>
    public ModuleResult<T> Invoke<T>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, bool writes, Func<T> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        try
        {
            Demand(authorization, actions);
            return new ModuleResult<T>.Succeeded(operation());
        }
        catch (Exception error) when (Recognize<T>(error, writes) is { } failed)
        {
            return failed;
        }
    }

    /// <summary>
    /// Demands the declared capabilities and awaits the operation once.
    /// </summary>
    public async ValueTask<ModuleResult<T>> InvokeAsync<T>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions,
        bool writes, Func<ValueTask<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        try
        {
            Demand(authorization, actions);
            return new ModuleResult<T>.Succeeded(await operation().ConfigureAwait(false));
        }
        catch (Exception error) when (Recognize<T>(error, writes) is { } failed)
        {
            return failed;
        }
    }

    /// <summary>
    /// Demands the checks of a typed request and awaits the operation once.
    /// </summary>
    /// <param name="authorization">The permissions and the budget of the caller.</param>
    /// <param name="checks">One check for each action that the request type demands.</param>
    /// <param name="writes">True when the operation writes, so that a failure states what it settled.</param>
    /// <param name="operation">The operation to run for a caller who may.</param>
    /// <typeparam name="T">The value the operation returns.</typeparam>
    /// <returns>The value of the operation, or the classified failure.</returns>
    public async ValueTask<ModuleResult<T>> InvokeRequestAsync<T>(ICapabilityAuthorization authorization, IReadOnlyList<CapabilityCheck> checks,
        bool writes, Func<ValueTask<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(operation);
        try
        {
            foreach (CapabilityCheck check in checks)
            {
                authorization.Demand(check);
            }

            return new ModuleResult<T>.Succeeded(await operation().ConfigureAwait(false));
        }
        catch (Exception error) when (Recognize<T>(error, writes) is { } failed)
        {
            return failed;
        }
    }

    /// <summary>
    /// Classifies a failure that an operation reports in its result and does not throw, such as what stopped a run
    /// that had stored a part before.
    /// </summary>
    /// <remarks>
    /// Every invocation classifies through this method, so a reported failure gets the kind, the message and the write
    /// outcome that it gets when the operation throws it.
    /// </remarks>
    /// <param name="error">The failure.</param>
    /// <param name="writes">True when the operation writes, so that the failure states what it settled.</param>
    /// <typeparam name="T">The value the operation returns when it succeeds.</typeparam>
    /// <returns>The classified failure, or <see langword="null"/> for a cancellation and for a failure that the module does not know.</returns>
    public ModuleResult<T>.Failed? Recognize<T>(Exception error, bool writes)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Classify(error) is { } known ? Failure<T>(known, writes) : null;
    }

    private static void Demand(ICapabilityAuthorization authorization, IReadOnlyList<string> actions)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(actions);
        foreach (string action in actions)
        {
            authorization.Demand(action);
        }
    }

    private ModuleOperationFailure? Classify(Exception error) => error switch
    {
        OperationCanceledException => null,
        // A module may say more about one of its actions. What it leaves out gets the message that holds for all of them.
        CapabilityDeniedException => classify(error) ?? new(ModuleFailure.Forbidden, deniedMessage, error),
        IBudgetRefusal => new(ModuleFailure.Throttled, error.Message) { WriteOutcome = WriteOutcome.Rejected },
        _ => classify(error)
    };

    private static ModuleResult<T>.Failed Failure<T>(ModuleOperationFailure failure, bool writes)
    {
        // An operation's evidence can settle an earlier send. The write declaration only supplies a default
        // for the current attempt when the module did not supply stronger evidence.
        WriteOutcome? outcome = failure.WriteOutcome ?? (failure.Failure switch
        {
            _ when !writes => null,
            ModuleFailure.OutcomeUnknown => WriteOutcome.Unknown,
            _ => WriteOutcome.Rejected
        });
        return new(ToolFailure.Create(failure.Failure, failure.Message, outcome, failure.Member), failure.Cause);
    }
}
