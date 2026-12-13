using System.Diagnostics.CodeAnalysis;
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
/// <item><description>Step 4, permission and budget. It demands the actions that the type declares, each as one check with the target as the type writes it, the request type and its version, the kind of installation and the door. That draws the permit of the rate limit.</description></item>
/// <item><description>Step 5, the contract. It computes the fingerprint of the request, and checks the preconditions and the input against the contract of the type. A request with text that is not valid Unicode has no fingerprint and is refused here like any other input that breaks the contract.</description></item>
/// <item><description>Step 7, run and commit. The handler of the type calls one application operation. For a type that completes in one commit, the store looks the request up, compares the precondition, draws the budget of the effect, writes and adds the row of the request, all inside one write.</description></item>
/// <item><description>Step 8, the receipt, for a success and for a refusal.</description></item>
/// <item><description>Step 9, the log line.</description></item>
/// </list>
/// <para>
/// The order of the steps is the body of one method of this class, so a step that moves, moves there. What a
/// permission check decides on is filled in one place beside it. From step 4 on the request names its type as it is
/// registered and its target as the request type writes it, whatever spelling the caller used.
/// </para>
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

    // The request as step 3 read it: the version that the installation offers, the target, and the request with the
    // type and the target in their one form.
    private sealed record Addressed(RegisteredRequest<TServices> Request, object Target, RequestEnvelope Envelope);

    // The order of steps 3 to 8 is this method and no other place: a step that moves, moves here.
    private async ValueTask<RequestReceipt> DecideAsync(RequestEnvelope envelope, RequestOrigin origin,
        IReadOnlyList<RegisteredRequest<TServices>> versions, ICapabilityAuthorization authorization, TServices services, Read read,
        CancellationToken cancellationToken)
    {
        // Step 3: the type, the version and the kind of the target.
        if (!TryAddress(envelope, versions, out Addressed? addressed, out RequestReceipt? unaddressed))
        {
            return unaddressed;
        }

        RegisteredRequest<TServices> request = addressed.Request;
        IReadOnlyList<CapabilityCheck> checks = ChecksOf(addressed, origin);

        // Step 4 demands the checks before the operation below runs. Steps 5 to 7 are that operation.
        ModuleResult<RequestResult> result = await _invocation.InvokeRequestAsync(authorization, checks, writes: true, () =>
        {
            // Step 5: the contract. The content is read here for the first time, so the fingerprint is computed here.
            if (!RequestFingerprint.TryOf(addressed.Envelope, out string? fingerprint, out string? unreadable))
            {
                // Text that is not valid Unicode has no canonical form. The request has no fingerprint, and its record holds none.
                return ValueTask.FromResult<RequestResult>(InvalidInput(
                    [new(unreadable, "holds text that is not valid Unicode, such as half of a surrogate pair.")]));
            }

            read.Fingerprint = fingerprint;
            if (BrokenContract(request, addressed.Envelope, out IReadOnlyDictionary<string, string> preconditions) is { } broken)
            {
                return ValueTask.FromResult<RequestResult>(broken);
            }

            // Step 6, the person's yes, has its place here. It is not built.

            // Step 7: run and commit. The store operation draws the budget inside its write, once it knows that the request is new.
            var entry = new RequestEntry(envelope.RequestId, request.Type.Name, request.Type.Version, fingerprint,
                addressed.Envelope.Target, origin, Confirmed);
            var budget = new RequestBudget(() =>
            {
                foreach (CapabilityCheck check in checks)
                {
                    authorization.Charge(check);
                }
            });
            return request.Type.RunAsync(services, entry, addressed.Target, addressed.Envelope.Input, preconditions, budget, cancellationToken);
        }).ConfigureAwait(false);

        // Step 8: the receipt.
        return ReceiptOf(envelope, request, result);
    }

    // Step 3. Finds the type and the version that a request names, and reads its target.
    private bool TryAddress(RequestEnvelope envelope, IReadOnlyList<RegisteredRequest<TServices>> versions,
        [NotNullWhen(true)] out Addressed? addressed, [NotNullWhen(false)] out RequestReceipt? refusal)
    {
        addressed = null;
        if (versions.Count == 0)
        {
            refusal = Refuse(envelope, new(RequestCode.UnknownType,
                $"This installation has no request type with that name. It offers {string.Join(", ", Registry.TypeNames)}.")
            {
                Next = $"The request types of this installation are listed at {Registry.CatalogueAddress}."
            });
            return false;
        }

        if (versions.FirstOrDefault(offered => offered.Type.Version == envelope.Version) is not { } request)
        {
            if (Registry.SuccessorOfRetired(envelope.Type, envelope.Version) is { } successor)
            {
                refusal = Refuse(envelope, new(RequestCode.ContractRetired,
                    $"This installation has retired that version of {versions[0].Type.Name}. The contract at {successor} follows it.")
                {
                    Next = $"Read the contract at {successor} and send the request in that version."
                }, successor);
                return false;
            }

            RegisteredRequest<TServices> newest = versions.Where(offered => offered.State == ContractState.Supported)
                .DefaultIfEmpty(versions[0]).MaxBy(offered => offered.Type.Version)!;
            string offeredVersions = string.Join(", ", versions.Select(offered => offered.Type.Version).Order()
                .Select(version => version.ToString(CultureInfo.InvariantCulture)));
            refusal = Refuse(envelope, new(RequestCode.UnsupportedVersion,
                $"This installation does not offer {newest.Type.Name} in that version. It offers version {offeredVersions}.")
            {
                Next = $"Read the contract at {newest.ContractAddress} and send the request in that version."
            });
            return false;
        }

        if (envelope.Target is null || request.Type.FindTarget(envelope.Target) is not { } target)
        {
            refusal = Refuse(envelope, new(RequestCode.InvalidTarget,
                $"The target does not name what {request.Type.Name} acts on. Its contract says: {request.Text.Target}")
            {
                Next = $"Read the contract at {request.ContractAddress}."
            });
            return false;
        }

        // From here on the request names its type as it is registered and its target as the type writes it.
        addressed = new(request, target, envelope with { Type = request.Type.Name, Target = request.Type.CanonicalTarget(target) });
        refusal = null;
        return true;
    }

    // The one place that fills what a permission check decides on. Step 4 demands these checks and step 7 charges them.
    private IReadOnlyList<CapabilityCheck> ChecksOf(Addressed addressed, RequestOrigin origin) =>
        [.. addressed.Request.Actions.Select(action => new CapabilityCheck(action, addressed.Envelope.Target, addressed.Request.Type.Name,
            addressed.Request.Type.Version, Registry.Kind, origin.Door))];

    // Step 5. Checks the preconditions and the input against the contract of the type.
    private static RequestResult.Refused? BrokenContract(RegisteredRequest<TServices> request, RequestEnvelope envelope,
        out IReadOnlyDictionary<string, string> preconditions)
    {
        IReadOnlyList<SchemaFault> faults = request.FindFaults(envelope, out preconditions);
        return faults.Count == 0 ? null : InvalidInput(faults);
    }

    // The refusal of step 5: every fault in the message, and the first field at fault.
    private static RequestResult.Refused InvalidInput(IReadOnlyList<SchemaFault> faults) =>
        new(RequestCode.InvalidInput, string.Join(" ", faults.Select(fault => $"{fault.Field} {fault.Reason}")))
        {
            Field = faults[0].Field,
            Next = "Read the contract, correct the request and send it again."
        };

    // Step 8. The receipt of a request that reached the permission step.
    private static RequestReceipt ReceiptOf(RequestEnvelope envelope, RegisteredRequest<TServices> request, ModuleResult<RequestResult> result)
    {
        if (result is ModuleResult<RequestResult>.Failed failed)
        {
            return Refuse(envelope, failed.Failure, failed.Cause);
        }

        return ((ModuleResult<RequestResult>.Succeeded)result).Value switch
        {
            RequestResult.Applied applied => Head(envelope, applied.Repeated ? RequestOutcome.AlreadyApplied : RequestOutcome.Applied) with
            {
                Effects = applied.Effects,
                Difference = applied.Difference,
                Next = applied.Next
            },
            RequestResult.Accepted accepted => request.Type.Completion == RequestCompletion.AsOperation
                ? Head(envelope, RequestOutcome.Accepted) with
                {
                    Operation = accepted.Operation,
                    Next = accepted.Next
                }
                : throw new InvalidOperationException(
                    $"The request type '{request.Type.Name}' completes in one commit, so its handler cannot answer that a request is accepted."),
            // A refusal that names a field sends the caller to the contract, which states the rule of that field.
            RequestResult.Refused refused => Refuse(envelope, refused,
                refused.Code == RequestCode.InvalidInput || refused.Field is not null ? request.ContractAddress : null)
        };
    }

    // What every receipt repeats of its request, as the caller sent it.
    private static RequestReceipt Head(RequestEnvelope envelope, RequestOutcome outcome) => new()
    {
        Type = envelope.Type ?? RequestRecord.UnknownType,
        Version = envelope.Version,
        RequestId = envelope.RequestId,
        Outcome = outcome
    };

    // A refusal that the pipeline or a handler decided, with its own code, and the address of a contract to read next.
    private static RequestReceipt Refuse(RequestEnvelope envelope, RequestResult.Refused refusal, string? contract = null) =>
        Head(envelope, refusal.Outcome) with
        {
            Code = refusal.Code,
            Message = refusal.Message,
            Field = refusal.Field,
            Contract = contract,
            Current = refusal.Current,
            Next = refusal.Next,
            Retry = refusal.Retry,
            Failure = ToolFailure.Create(refusal.Code.Failure(), refusal.Message, refusal.Outcome.ToWriteOutcome()),
            Cause = refusal.Cause
        };

    // A failure that the permission step or the classifier of the module gave a kind. The kind selects the code.
    private static RequestReceipt Refuse(RequestEnvelope envelope, ToolFailure failure, Exception? cause)
    {
        var outcome = (failure.WriteOutcome ?? WriteOutcome.Rejected).ToRequestOutcome();
        return Head(envelope, outcome) with
        {
            Code = failure.Failure.ToRequestCode(),
            Message = failure.Message,
            Next = outcome == RequestOutcome.Unknown
                ? "Send the same request again with the same requestId. A repeat returns the first result."
                : null,
            Failure = failure,
            Cause = cause
        };
    }
}
