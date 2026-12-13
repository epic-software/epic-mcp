using System.Globalization;
using Epic.Mcp;

namespace Epic.Requests;

/// <summary>
/// Takes one typed request through the steps that every request passes, in one order, and answers with a receipt.
/// </summary>
/// <remarks>
/// <para>
/// A request arrives here after its transport and after the check of its envelope, which are steps 1 and 2 and
/// belong to the door it came through. The pipeline does the rest:
/// </para>
/// <list type="number">
/// <item><description>Step 3, the request type. It finds the type and the version in the registry of this installation, refuses a retired version with the address of the contract that follows it, and reads the target as the kind of thing the type acts on.</description></item>
/// <item><description>Step 4, permission and budget. It demands the actions that the type declares, each with the target, the request type, the kind of installation and the door. That draws the permit of the rate limit.</description></item>
/// <item><description>Step 5, the contract. It checks the preconditions and the input against the contract of the type, and computes the fingerprint of the request.</description></item>
/// <item><description>Step 7, run and commit. The handler of the type calls one application operation. For a type that completes in one commit, the store looks the request up, compares the precondition, draws the budget of the effect, writes and adds the row of the request, all inside one write.</description></item>
/// <item><description>Step 8, the receipt, for a success and for a refusal.</description></item>
/// <item><description>Step 9, the log line.</description></item>
/// </list>
/// <para>
/// The order carries rules. A call that names no offered type or version, or a target of the wrong kind, uses no
/// permit and no budget. The type is found before the permission, because the actions depend on the type. The
/// input is read only for a caller who may run the type, so a caller who may not learns nothing about their input.
/// The permission comes before the store sees the request, so a caller who lost it does not get the kept receipt of
/// an earlier request by knowing its ID. The budget of the effect is drawn last, inside the write, so a request that
/// the contract refuses and a repeat cost a permit of the rate limit and nothing of that budget. Step 6, the
/// person's yes for a type that needs one, has its place between the contract and the run. No request type needs it
/// yet, and it is not built, so no request is recorded as confirmed.
/// </para>
/// <para>
/// The pipeline keeps nothing between two requests and is safe for concurrent use. A failure that the classifier of
/// the module does not know, and a cancellation, leave it as the exception they are and are not recorded.
/// </para>
/// </remarks>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
public sealed class RequestPipeline<TServices>
{
    private readonly ModuleInvocation _invocation;
    private readonly IRequestRecorder _recorder;

    /// <summary>
    /// Creates the pipeline of one module in one installation.
    /// </summary>
    /// <param name="registry">The request types that the installation offers.</param>
    /// <param name="invocation">The permission step and the failure policy of the module, shared with its other doors.</param>
    /// <param name="recorder">Takes the record of each request.</param>
    public RequestPipeline(RequestRegistry<TServices> registry, ModuleInvocation invocation, IRequestRecorder recorder)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentNullException.ThrowIfNull(recorder);
        Registry = registry;
        _invocation = invocation;
        _recorder = recorder;
    }

    /// <summary>
    /// Gets the request types that this pipeline runs.
    /// </summary>
    public RequestRegistry<TServices> Registry { get; }

    /// <summary>
    /// Runs one request and records it.
    /// </summary>
    /// <param name="envelope">The request.</param>
    /// <param name="origin">The door the request came through and who asked, as the door itself states them.</param>
    /// <param name="authorization">The permissions and the budget of the caller of this request.</param>
    /// <param name="services">The application operations of the storage that the request acts on.</param>
    /// <param name="cancellationToken">Cancels the request before its operation commits.</param>
    /// <returns>The receipt: what the request made, or why it was refused and what that settled.</returns>
    /// <exception cref="OperationCanceledException">The request was cancelled. Its commit may or may not have happened.</exception>
    /// <exception cref="InvalidOperationException">
    /// The handler of a request type that completes in one commit answered that the request is accepted as an
    /// operation. That is a programming error of the request type.
    /// </exception>
    public async ValueTask<RequestReceipt> RunAsync(RequestEnvelope envelope, RequestOrigin origin, ICapabilityAuthorization authorization,
        TServices services, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(services);
        IReadOnlyList<RegisteredRequest<TServices>> versions = Registry.Versions(envelope.Type);
        var read = new Read();
        RequestReceipt receipt = await DecideAsync(envelope, origin, versions, authorization, services, read, cancellationToken)
            .ConfigureAwait(false);
        // The name a request gave for a type that is not registered is the caller's text, so the record does not hold it.
        string type = versions.Count == 0 ? RequestRecord.UnknownType : versions[0].Type.Name;
        _recorder.Record(new(type, envelope.Version, envelope.RequestId, receipt.Outcome, receipt.Code, origin.Door, Confirmed, read.Fingerprint));
        return receipt;
    }

    // Step 6 is not built, so nobody said yes to any request.
    private const bool Confirmed = false;

    // What the pipeline learned of a request once it read its content.
    private sealed class Read
    {
        internal string? Fingerprint { get; set; }
    }

    private async ValueTask<RequestReceipt> DecideAsync(RequestEnvelope envelope, RequestOrigin origin,
        IReadOnlyList<RegisteredRequest<TServices>> versions, ICapabilityAuthorization authorization, TServices services, Read read,
        CancellationToken cancellationToken)
    {
        // Step 3: the type, the version and the kind of the target.
        if (versions.Count == 0)
        {
            return Refuse(envelope, new(RequestCode.UnknownType,
                $"This installation has no request type with that name. It offers {string.Join(", ", Registry.TypeNames)}.")
            {
                Next = $"The request types of this installation are listed at {Registry.CatalogueAddress}."
            });
        }

        if (versions.FirstOrDefault(offered => offered.Type.Version == envelope.Version) is not { } request)
        {
            if (Registry.SuccessorOfRetired(envelope.Type, envelope.Version) is { } successor)
            {
                return Refuse(envelope, new(RequestCode.ContractRetired,
                    $"This installation has retired that version of {versions[0].Type.Name}. The contract at {successor} follows it.")
                {
                    Next = $"Read the contract at {successor} and send the request in that version."
                }, successor);
            }

            RegisteredRequest<TServices> newest = versions.Where(offered => offered.State == ContractState.Supported)
                .DefaultIfEmpty(versions[0]).MaxBy(offered => offered.Type.Version)!;
            string offeredVersions = string.Join(", ", versions.Select(offered => offered.Type.Version).Order()
                .Select(version => version.ToString(CultureInfo.InvariantCulture)));
            return Refuse(envelope, new(RequestCode.UnsupportedVersion,
                $"This installation does not offer {newest.Type.Name} in that version. It offers version {offeredVersions}.")
            {
                Next = $"Read the contract at {newest.ContractAddress} and send the request in that version."
            });
        }

        if (envelope.Target is null || request.Type.FindTarget(envelope.Target) is not { } target)
        {
            return Refuse(envelope, new(RequestCode.InvalidTarget,
                $"The target does not name what {request.Type.Name} acts on. Its contract says: {request.Text.Target}")
            {
                Next = $"Read the contract at {request.ContractAddress}."
            });
        }

        // Step 4 demands the actions before the operation below runs. Steps 5 and 7 are that operation.
        var context = new CapabilityContext(request.Type.Name, Registry.Kind, origin.Door);
        ModuleResult<RequestResult> result = await _invocation.InvokeAsync(authorization, request.Actions, envelope.Target, context, writes: true, () =>
        {
            read.Fingerprint = RequestFingerprint.Of(envelope);
            IReadOnlyList<SchemaFault> faults = request.FindFaults(envelope, out IReadOnlyDictionary<string, string> preconditions);
            if (faults.Count > 0)
            {
                return ValueTask.FromResult<RequestResult>(new RequestResult.Refused(RequestCode.InvalidInput,
                    string.Join(" ", faults.Select(fault => $"{fault.Field} {fault.Reason}")))
                {
                    Field = faults[0].Field,
                    Next = "Read the contract, correct the request and send it again."
                });
            }

            var entry = new RequestEntry(envelope.RequestId, request.Type.Name, request.Type.Version, read.Fingerprint, envelope.Target, origin,
                Confirmed);
            // The store operation draws this inside its write, once it knows that the request is new.
            var budget = new RequestBudget(() =>
            {
                foreach (string action in request.Actions)
                {
                    authorization.Charge(action, envelope.Target, context);
                }
            });
            return request.Type.RunAsync(services, entry, target, envelope.Input, preconditions, budget, cancellationToken);
        }).ConfigureAwait(false);

        // Step 8: the receipt.
        if (result is ModuleResult<RequestResult>.Failed failed)
        {
            return Refuse(envelope, failed.Failure, failed.Cause);
        }

        return ((ModuleResult<RequestResult>.Succeeded)result).Value switch
        {
            RequestResult.Applied applied => new RequestReceipt
            {
                Type = envelope.Type,
                Version = envelope.Version,
                RequestId = envelope.RequestId,
                Outcome = applied.Repeated ? RequestOutcome.AlreadyApplied : RequestOutcome.Applied,
                Effects = applied.Effects,
                Difference = applied.Difference,
                Next = applied.Next
            },
            RequestResult.Accepted accepted => request.Type.Completion == RequestCompletion.AsOperation
                ? new RequestReceipt
                {
                    Type = envelope.Type,
                    Version = envelope.Version,
                    RequestId = envelope.RequestId,
                    Outcome = RequestOutcome.Accepted,
                    Operation = accepted.Operation,
                    Next = accepted.Next
                }
                : throw new InvalidOperationException(
                    $"The request type '{request.Type.Name}' completes in one commit, so its handler cannot answer that a request is accepted."),
            RequestResult.Refused refused => Refuse(envelope, refused, refused.Code == RequestCode.InvalidInput ? request.ContractAddress : null)
        };
    }

    // A refusal that the pipeline or a handler decided, with its own code, and the address of a contract to read next.
    private static RequestReceipt Refuse(RequestEnvelope envelope, RequestResult.Refused refusal, string? contract = null) => new()
    {
        Type = envelope.Type ?? RequestRecord.UnknownType,
        Version = envelope.Version,
        RequestId = envelope.RequestId,
        Outcome = refusal.Outcome,
        Code = refusal.Code,
        Message = refusal.Message,
        Field = refusal.Field,
        Contract = contract,
        Current = refusal.Current,
        Next = refusal.Next,
        Failure = ToolFailure.Create(refusal.Code.Failure(), refusal.Message, refusal.Outcome.ToWriteOutcome())
    };

    // A failure that the permission step or the classifier of the module gave a kind. The kind selects the code.
    private static RequestReceipt Refuse(RequestEnvelope envelope, ToolFailure failure, Exception? cause)
    {
        RequestOutcome outcome = RequestOutcomes.Of(failure.WriteOutcome ?? WriteOutcome.Rejected);
        return new()
        {
            Type = envelope.Type,
            Version = envelope.Version,
            RequestId = envelope.RequestId,
            Outcome = outcome,
            Code = RequestCodes.Of(failure.Failure),
            Message = failure.Message,
            Next = outcome == RequestOutcome.Unknown
                ? "Send the same request again with the same requestId. A repeat returns the first result."
                : null,
            Failure = failure,
            Cause = cause
        };
    }
}
