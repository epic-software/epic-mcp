using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index.Pairing;
using Epic.Requests;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Builds the receipt of a fetch or a publish from what the run reports.
/// </summary>
/// <remarks>
/// <para>
/// The receipt is the one of the request library. A fetch and a publish write in more than one commit, so they do not
/// pass the pipeline of typed requests, which completes a request in one commit. This class gives their receipts the
/// same members, outcomes and codes.
/// </para>
/// <para>
/// The outcome follows from two facts of a run. It ran to its end and stored something: applied. It ran to its end
/// and stored nothing: already applied. It stopped and stored something: partly applied, with the code of what
/// stopped it. It stopped and stored nothing: the refusal of what stopped it.
/// </para>
/// <para>
/// The library keeps two of its tables to itself: the code of a failure kind and the outcome of a write outcome. This
/// class repeats both, because a run that stopped arrives here as a classified failure, as it does in the pipeline.
/// </para>
/// </remarks>
internal static class TransferReceipts
{
    private const string AlreadyThere = "already_there";
    private const string Left = "left";

    /// <summary>
    /// Derives the request ID of a publish from its plan.
    /// </summary>
    /// <remarks>
    /// A publish has no request ID of its own: the plan names the request. The same plan gives the same ID on every
    /// call, so a repeat carries the ID of the first call. The ID is the head of the SHA-256 digest of the request
    /// type and the plan, marked as a version 8 UUID.
    /// </remarks>
    /// <param name="plan">The text of the plan, in its one form when it is a plan.</param>
    /// <returns>The request ID.</returns>
    internal static Guid PublishRequestId(string plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes($"{TransferVocabulary.Publish.Type}:{plan}"), digest);
        digest[6] = (byte)((digest[6] & 0x0F) | 0x80);
        digest[8] = (byte)((digest[8] & 0x3F) | 0x80);
        return new Guid(digest[..16], bigEndian: true);
    }

    /// <summary>
    /// Gets the address of the thing that a step speaks of.
    /// </summary>
    /// <param name="index">The index of the run.</param>
    /// <param name="step">The step.</param>
    /// <returns>The address, or <see langword="null"/> for a folder, which has none.</returns>
    /// <exception cref="FormatException">The step of a dossier does not hold the ID of the dossier in the form with dashes.</exception>
    internal static string? AddressOf(IndexDestination index, TransferStep step)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(step);
        return step.Kind switch
        {
            PairedKind.Index => IndexAddress.OfIndex(index.WorkspaceId, index.ShortKey),
            PairedKind.Document => IndexAddress.OfDocument(index.WorkspaceId, index.ShortKey, step.Id),
            PairedKind.Dossier => IndexAddress.OfDossier(index.WorkspaceId, index.ShortKey, Guid.ParseExact(step.Id, "D")),
            _ => null
        };
    }

    /// <summary>
    /// Gets what a run made, in the form that a receipt names it and that is kept under the plan of a publish.
    /// </summary>
    /// <remarks>
    /// The index, each document and each dossier is one effect. A folder has no address, so the folders are counted
    /// in the difference and are no effects.
    /// </remarks>
    /// <param name="words">The words of the fetch or of the publish.</param>
    /// <param name="transfer">What the run reports.</param>
    /// <returns>The effects and the one line that says what changed.</returns>
    internal static RequestMade Made(TransferVocabulary words, IndexTransfer transfer)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(transfer);
        var effects = new List<RequestEffect>();
        foreach (TransferStep step in transfer.Steps)
        {
            if (AddressOf(transfer.Index, step) is { } address)
            {
                effects.Add(new($"{FateOf(words, step.Fate)}_{TransferWords.NameOf(step.Kind)}", address, step.PreviousRevision?.ToString("D"),
                    step.Revision?.ToString("D"))
                { Reason = step.Reason });
            }
        }

        return new(effects, Difference(words, transfer.Steps));
    }

    /// <summary>
    /// Builds the receipt of a run.
    /// </summary>
    /// <param name="words">The words of the fetch or of the publish.</param>
    /// <param name="requestId">The ID of the request.</param>
    /// <param name="transfer">What the run reports.</param>
    /// <param name="authorization">The permissions of the caller, for the classification of what stopped the run.</param>
    /// <returns>The receipt, with the outcome that the two facts of the run give.</returns>
    internal static RequestReceipt Of(TransferVocabulary words, Guid requestId, IndexTransfer transfer, ICapabilityAuthorization authorization)
    {
        RequestMade made = Made(words, transfer);
        if (Stopped(transfer, authorization) is not { } stopped)
        {
            return Head(words, requestId, transfer.StoredSomething ? RequestOutcome.Applied : RequestOutcome.AlreadyApplied) with
            {
                Effects = made.Effects,
                Difference = made.Difference,
                Next = transfer.Steps.Any(step => step.Fate == TransferFate.Left) ? words.AfterLeft : null
            };
        }

        if (!transfer.StoredSomething)
        {
            return Refuse(words, requestId, stopped.Failure, stopped.Cause, words.AfterStop);
        }

        return Head(words, requestId, RequestOutcome.PartlyApplied) with
        {
            Effects = made.Effects,
            Difference = made.Difference,
            Code = CodeOf(stopped.Failure.Failure),
            Message = stopped.Failure.Message,
            Next = words.AfterStop,
            // Part of the run committed. So the failure states no outcome for the whole call, unless a write is unsettled.
            Failure = stopped.Failure with { WriteOutcome = stopped.Failure.WriteOutcome == WriteOutcome.Unknown ? WriteOutcome.Unknown : null },
            Cause = stopped.Cause
        };
    }

    /// <summary>
    /// Builds the receipt of a repeat of a publish that completed earlier.
    /// </summary>
    /// <param name="requestId">The ID of the request, which the plan gives.</param>
    /// <param name="made">What the first call made, as it was kept.</param>
    /// <returns>The receipt, which names the effects of the first call.</returns>
    internal static RequestReceipt Repeat(Guid requestId, RequestMade made)
    {
        ArgumentNullException.ThrowIfNull(made);
        return Head(TransferVocabulary.Publish, requestId, RequestOutcome.AlreadyApplied) with
        {
            Effects = made.Effects,
            Difference = made.Difference,
            Next = made.Effects.Any(effect => effect.Kind.StartsWith(Left + "_", StringComparison.Ordinal)) ? TransferVocabulary.Publish.AfterLeft : null
        };
    }

    /// <summary>
    /// Builds the receipt of a refusal that the tool decided itself, before anything was written.
    /// </summary>
    /// <param name="words">The words of the fetch or of the publish.</param>
    /// <param name="requestId">The ID of the request.</param>
    /// <param name="code">The reason.</param>
    /// <param name="message">The reason in one or two sentences that the caller can act on.</param>
    /// <param name="field">The argument that the fault is in, or <see langword="null"/>.</param>
    /// <param name="next">What the caller would do now, in one sentence, or <see langword="null"/>.</param>
    /// <returns>The receipt.</returns>
    internal static RequestReceipt Refuse(TransferVocabulary words, Guid requestId, RequestCode code, string message, string? field = null,
        string? next = null) =>
        Head(words, requestId, RequestOutcome.Rejected) with
        {
            Code = code,
            Message = message,
            Field = field,
            Next = next,
            Failure = ToolFailure.Create(code.Failure(), message, WriteOutcome.Rejected)
        };

    /// <summary>
    /// Builds the receipt of a refusal from a failure that the permission step or the classifier of the module gave a kind.
    /// </summary>
    /// <param name="words">The words of the fetch or of the publish.</param>
    /// <param name="requestId">The ID of the request.</param>
    /// <param name="failure">The classified failure.</param>
    /// <param name="cause">The exception behind it, for the log.</param>
    /// <param name="next">What the caller would do now. Without it, a refusal whose write is unsettled says how to go on.</param>
    /// <returns>The receipt.</returns>
    internal static RequestReceipt Refuse(TransferVocabulary words, Guid requestId, ToolFailure failure, Exception? cause, string? next = null)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(failure);
        RequestOutcome outcome = OutcomeOf(failure.WriteOutcome ?? WriteOutcome.Rejected);
        return Head(words, requestId, outcome) with
        {
            Code = CodeOf(failure.Failure),
            Message = failure.Message,
            Next = next ?? (outcome == RequestOutcome.Unknown ? words.AfterStop : null),
            Failure = failure,
            Cause = cause
        };
    }

    /// <summary>
    /// Classifies what stopped a run.
    /// </summary>
    /// <remarks>
    /// The failure is thrown once more inside the invocation of the module. So it gets the kind, the message and the
    /// write outcome that it would have got had the tool thrown it, and no second policy exists for a run.
    /// </remarks>
    /// <param name="transfer">What the run reports.</param>
    /// <param name="authorization">The permissions of the caller. Nothing is demanded here.</param>
    /// <returns>The classified failure, or <see langword="null"/> for a run that reached its end.</returns>
    /// <exception cref="Exception">What stopped the run is a failure that the module does not know. It leaves as the exception it is.</exception>
    internal static ModuleResult<IndexTransfer>.Failed? Stopped(IndexTransfer transfer, ICapabilityAuthorization authorization)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        if (transfer.Stopped is not { } stopped)
        {
            return null;
        }

        return IndexToolEnvelope.Invocation.Invoke(authorization, [], writes: true, () =>
        {
            ExceptionDispatchInfo.Throw(stopped);
            return transfer;
        }) as ModuleResult<IndexTransfer>.Failed;
    }

    private static string FateOf(TransferVocabulary words, TransferFate fate) => fate switch
    {
        TransferFate.Done => words.Done,
        TransferFate.AlreadyThere => AlreadyThere,
        TransferFate.Left => Left,
        _ => throw new ArgumentOutOfRangeException(nameof(fate))
    };

    // One line such as "Sent 1 folder, 2 documents and 1 dossier. Left 1 dossier."
    private static string Difference(TransferVocabulary words, IReadOnlyList<TransferStep> steps)
    {
        string done = TransferWords.Count(steps.Where(step => step.Fate == TransferFate.Done));
        string there = TransferWords.Count(steps.Where(step => step.Fate == TransferFate.AlreadyThere));
        string left = TransferWords.Count(steps.Where(step => step.Fate == TransferFate.Left));
        var line = new StringBuilder(done.Length == 0 ? $"{words.Did} nothing." : $"{words.Did} {done}.");
        if (there.Length > 0)
        {
            line.Append(" Already there: ").Append(there).Append('.');
        }

        if (left.Length > 0)
        {
            line.Append(" Left ").Append(left).Append('.');
        }

        return line.ToString();
    }

    // What every receipt repeats of its request.
    private static RequestReceipt Head(TransferVocabulary words, Guid requestId, RequestOutcome outcome) => new()
    {
        Type = words.Type,
        Version = TransferVocabulary.Version,
        RequestId = requestId,
        Outcome = outcome
    };

    // The table of the request library for a failure that arrives classified and not as a refusal with a code of its own.
    private static RequestCode CodeOf(ModuleFailure failure) => failure switch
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

    // The table of the request library for the outcome of a request that failed with a stated write outcome.
    private static RequestOutcome OutcomeOf(WriteOutcome outcome) => outcome switch
    {
        WriteOutcome.Rejected => RequestOutcome.Rejected,
        WriteOutcome.NotCommitted => RequestOutcome.NotCommitted,
        WriteOutcome.Unknown => RequestOutcome.Unknown,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome))
    };
}
