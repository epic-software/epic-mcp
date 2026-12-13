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
/// <param name="deniedMessage">Text returned when a capability is denied.</param>
/// <param name="classify">Classifies the exception types that the module exposes to callers.</param>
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
        catch (Exception error) when (Classify(error) is { } known)
        {
            return Failure<T>(known, writes);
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
        catch (Exception error) when (Classify(error) is { } known)
        {
            return Failure<T>(known, writes);
        }
    }

    /// <summary>
    /// Demands the declared capabilities for one target of a typed request and awaits the operation once.
    /// </summary>
    /// <param name="authorization">The permissions and the budget of the caller.</param>
    /// <param name="actions">The actions that the request type demands.</param>
    /// <param name="target">The address the request acts on.</param>
    /// <param name="context">The request type, the kind of installation and the door.</param>
    /// <param name="writes">True when the operation writes, so that a failure states what it settled.</param>
    /// <param name="operation">The operation to run for a caller who may.</param>
    /// <typeparam name="T">The value the operation returns.</typeparam>
    /// <returns>The value of the operation, or the classified failure.</returns>
    public async ValueTask<ModuleResult<T>> InvokeAsync<T>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions,
        string target, CapabilityContext context, bool writes, Func<ValueTask<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(operation);
        try
        {
            foreach (string action in actions)
            {
                authorization.Demand(action, target, context);
            }

            return new ModuleResult<T>.Succeeded(await operation().ConfigureAwait(false));
        }
        catch (Exception error) when (Classify(error) is { } known)
        {
            return Failure<T>(known, writes);
        }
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
        CapabilityDeniedException => new(ModuleFailure.Forbidden, deniedMessage, error),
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
        return new(ToolFailure.Create(failure.Failure, failure.Message, outcome), failure.Cause);
    }
}
