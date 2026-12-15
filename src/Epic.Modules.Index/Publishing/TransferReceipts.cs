using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Mcp;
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
/// The retry class and the next step are one advice, and they follow from what the run left behind. When it stored
/// something, met something or lost an answer, the places no longer are what the request named: a publish of the same
/// plan is refused, so the caller previews or fetches again. Only a run that changed nothing can be sent as it was,
/// and there the code decides.
/// </para>
/// <para>
/// A run that stopped arrives here as a classified failure, as it does in the pipeline, and gets its code and its
/// outcome from the same tables of the library.
/// </para>
/// </remarks>
internal static class TransferReceipts
{
    private const string AlreadyThere = "already_there";
    private const string Left = "left";
    private const string Unconfirmed = "unconfirmed";
    private const string HostIsBusy = "The host is handling too many requests, so this stopped before its end.";
    private const string HostUnreachable = "The host could not be reached any more, so this stopped before its end.";
    private const string SignInUnavailable = "The sign-in for the host could not be used any more, so this stopped before its end.";

    private const string SignInChanged =
        "Somebody signed in again on this PC while this ran, so it stopped: what one person started does not go on as another.";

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
        return step.Kind == PairedKind.Folder ? null : EffectAddress(index, step.Kind, step.Id);
    }

    private static string EffectAddress(IndexDestination index, PairedKind kind, string id) => kind switch
    {
        PairedKind.Index or PairedKind.Folder => IndexAddress.OfIndex(index.WorkspaceId, index.ShortKey),
        PairedKind.Document => IndexAddress.OfDocument(index.WorkspaceId, index.ShortKey, id),
        PairedKind.Dossier => IndexAddress.OfDossier(index.WorkspaceId, index.ShortKey, Guid.ParseExact(id, "D")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>
    /// Gets what a run made, in the form that a receipt names it and that is kept under the plan of a publish.
    /// </summary>
    /// <remarks>
    /// Folders share the index address, so their names distinguish a failed write from later skipped writes.
    /// A thing whose write was sent and not answered is neither stored nor left:
    /// it has a kind of its own and is counted apart.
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
            string address = EffectAddress(transfer.Index, step.Kind, step.Id);
            effects.Add(new($"{FateOf(words, step.Fate)}_{TransferWords.NameOf(step.Kind)}", address,
                step.PreviousRevision?.ToString("D"), step.Revision?.ToString("D"))
            {
                Name = step.Kind == PairedKind.Folder ? step.Name : null,
                Reason = step.Reason
            });
        }

        return new(effects, Difference(words, transfer.Steps));
    }

    /// <summary>
    /// Builds the receipt of a run.
    /// </summary>
    /// <param name="words">The words of the fetch or of the publish.</param>
    /// <param name="requestId">The ID of the request.</param>
    /// <param name="transfer">What the run reports.</param>
    /// <returns>
    /// The receipt. A run that stopped, or in which a step was refused that the run set out to do, is partly applied
    /// when it stored something and refused when it did not.
    /// </returns>
    internal static RequestReceipt Of(TransferVocabulary words, Guid requestId, IndexTransfer transfer)
    {
        RequestMade made = Made(words, transfer);
        if (Stopped(transfer) is not { } stopped)
        {
            if (transfer.FellShort)
            {
                return OfRefusedSteps(words, requestId, transfer, made);
            }

            return Head(words, requestId, transfer.StoredSomething ? RequestOutcome.Applied : RequestOutcome.AlreadyApplied) with
            {
                Effects = made.Effects,
                Difference = made.Difference,
                Next = transfer.Steps.Any(step => step.Fate == TransferFate.Left) ? words.AfterLeft : null
            };
        }

        string message = StopMessage(transfer, stopped.Failure);
        if (!transfer.StoredSomething)
        {
            RequestReceipt refusal = Refuse(words, requestId, stopped.Failure with { Message = message }, stopped.Cause);
            if (!MayHaveChanged(transfer, stopped.Failure))
            {
                return refusal with { Next = refusal.Retry == RequestRetry.Wait ? words.AfterWait : null };
            }

            RequestReceipt again = refusal with { Retry = RequestRetry.Refresh, Next = words.AfterStop };
            // Nothing else in such a receipt says which thing may be stored, so the effects name it.
            return transfer.Steps.Any(step => step.Fate == TransferFate.Unconfirmed)
                ? again with { Effects = made.Effects, Difference = made.Difference }
                : again;
        }

        return Head(words, requestId, RequestOutcome.PartlyApplied) with
        {
            Effects = made.Effects,
            Difference = made.Difference,
            Code = stopped.Failure.Failure.ToRequestCode(),
            Retry = RequestRetry.Refresh,
            Message = message,
            Next = words.AfterStop,
            // Part of the run committed. So the failure states no outcome for the whole call, unless a write is unsettled.
            Failure = stopped.Failure with
            {
                Message = message,
                WriteOutcome = stopped.Failure.WriteOutcome == WriteOutcome.Unknown ? WriteOutcome.Unknown : null
            },
            Cause = stopped.Cause
        };
    }

    /// <summary>
    /// Says what stopped a run, for a reader who also sees what the run stored.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What a storage or a budget says is about one call: nothing was stored, so repeat it as it was. That is wrong for a
    /// run that changed something, whose plan no longer fits, so such a run gets a sentence of its own. It names what
    /// stopped the run and claims nothing about what came before it: the effects and the steps say that.
    /// </para>
    /// <para>
    /// A write whose answer was lost gets one too. The sentence of the storage tells the caller of one write to repeat
    /// it. Here that write is a step of a run: the next preview or fetch finds out whether it was stored, and a write
    /// that is repeated outside a publish would reach the host without the person's yes.
    /// </para>
    /// </remarks>
    /// <param name="transfer">What the run reports.</param>
    /// <param name="failure">The classified failure that stopped it.</param>
    /// <returns>The message.</returns>
    internal static string StopMessage(IndexTransfer transfer, ToolFailure failure)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        ArgumentNullException.ThrowIfNull(failure);
        if (failure.WriteOutcome == WriteOutcome.Unknown)
        {
            return AnswerLost(transfer);
        }

        if (!MayHaveChanged(transfer, failure))
        {
            return failure.Message;
        }

        return transfer.Stopped switch
        {
            ShareBudgetExceededException budget => BudgetSpent(transfer, budget),
            IndexThrottledException { RetryAfter: { } wait } => $"{HostIsBusy} {Wait(wait)}, then go on with the rest.",
            IndexThrottledException => $"{HostIsBusy} Wait a minute, then go on with the rest.",
            IndexStorageException { Reason: IndexStorageFailureReason.SignInChanged } => SignInChanged,
            IndexStorageException { Reason: IndexStorageFailureReason.SignInUnavailable } => SignInUnavailable,
            IndexStorageException { Reason: IndexStorageFailureReason.HostUnreachable } => HostUnreachable,
            IndexRuleException { Member: PairingRefusals.Plan } => failure.Message,
            IndexAccessDeniedException => "The transfer stopped because access was refused. Check the completed steps before continuing.",
            _ => "The transfer stopped before it finished. Check the completed steps before continuing."
        };
    }

    private static string AnswerLost(IndexTransfer transfer)
    {
        TransferStep? lost = transfer.Steps.FirstOrDefault(step => step.Fate == TransferFate.Unconfirmed);
        string what = lost is null ? "what it wrote" : $"the {TransferWords.NameOf(lost.Kind)} \"{TransferWords.OneLine(lost.Name)}\"";
        return $"The answer to the last write was lost, so {what} may or may not be stored. Nothing was tried after it.";
    }

    // The budget gives back one write at a time. A caller who comes back after the first one gets to send one thing, and
    // asks the person again for it. So the time is that for everything that is left, or for a full budget when that is less.
    private static string BudgetSpent(IndexTransfer transfer, ShareBudgetExceededException budget)
    {
        const string Limit = "The limit on writes to the host was reached before everything was sent.";
        int left = transfer.Unattempted;
        int next = Math.Clamp(left, 1, Math.Max(1, budget.Burst));
        string wait = Wait(budget.RetryAfter + ((next - 1) * budget.Replenishment));
        return next >= left
            ? $"{Limit} {wait}, then go on with the rest."
            : string.Create(CultureInfo.InvariantCulture, $"{Limit} {wait}, then go on: the next {next} of the {left} that are left can go then.");
    }

    private static string Wait(TimeSpan wait)
    {
        long seconds = Math.Max(1, (long)Math.Ceiling(wait.TotalSeconds));
        return string.Create(CultureInfo.InvariantCulture, $"Wait {seconds} second{(seconds == 1 ? "" : "s")}");
    }

    // Whether a place can hold something else than when the request was made: the run stored something, found something
    // that was not there before, detected a change since comparison or lost the answer to a write.
    private static bool MayHaveChanged(IndexTransfer transfer, ToolFailure? stopped) =>
        transfer.ComparisonPassed || stopped?.WriteOutcome == WriteOutcome.Unknown || transfer.Steps.Any(step => step.Fate != TransferFate.Left);

    // The run reached its end, and a storage refused a step that the run set out to do, such as a document that is
    // larger than the host takes in one request. What was stored stays. A run in which every step was refused stored
    // nothing, and that is a refusal: it must not read as a run that had nothing to do.
    private static RequestReceipt OfRefusedSteps(TransferVocabulary words, Guid requestId, IndexTransfer transfer, RequestMade made)
    {
        string reasons = TransferWords.Reasons(transfer.Steps.Where(step => step.Fate == TransferFate.Left));
        if (!transfer.StoredSomething)
        {
            RequestReceipt refusal = Refuse(words, requestId, RequestCode.RuleViolated, $"Nothing was {words.Done}. {reasons}", next: words.AfterLeft);
            // A thing that is not as it was compared leaves nothing to mend in the request: the same call compares again.
            return transfer.ComparisonPassed ? refusal with { Retry = RequestRetry.Refresh, Next = words.AfterStop }
                : MayHaveChanged(transfer, stopped: null) ? refusal with { Retry = RequestRetry.Refresh } : refusal;
        }

        string message = $"Not everything was {words.Done}. {reasons}";
        return Head(words, requestId, RequestOutcome.PartlyApplied) with
        {
            Effects = made.Effects,
            Difference = made.Difference,
            Code = RequestCode.RuleViolated,
            Retry = RequestRetry.Refresh,
            Message = message,
            Next = words.AfterLeft,
            Failure = ToolFailure.Create(RequestCode.RuleViolated.Failure(), message)
        };
    }

    /// <summary>
    /// A restored host can have the same index with only part of the earlier publication.
    /// </summary>
    internal static bool Confirmed(RequestMade made, IndexComparison comparison)
    {
        if (!comparison.OnTheHost || !comparison.WorkspaceOnTheHost)
        {
            return false;
        }

        var held = new Dictionary<(string Address, string? Name), (string Kind, string? Revision)>();
        foreach (PairedThing thing in comparison.Things)
        {
            if (thing.State is PairedState.OnlyLocal or PairedState.Clash)
            {
                continue;
            }

            string address = EffectAddress(comparison.Index, thing.Kind, thing.Id);
            string? name = thing.Kind == PairedKind.Folder ? IndexNameKey.Write(thing.Name) : null;
            held[(address, name)] = (TransferWords.NameOf(thing.Kind), thing.HostRevision?.ToString("D"));
        }

        bool confirmed = false;
        foreach (RequestEffect effect in made.Effects)
        {
            if (effect.Kind.StartsWith(Left + "_", StringComparison.Ordinal))
            {
                continue;
            }

            string? name = effect.Name is null ? null : IndexNameKey.Write(effect.Name);
            if (!held.TryGetValue((effect.Address, name), out (string Kind, string? Revision) item) || item.Revision != effect.Revision
                || (effect.Kind != $"{TransferVocabulary.Publish.Done}_{item.Kind}" && effect.Kind != $"{AlreadyThere}_{item.Kind}"))
            {
                return false;
            }

            confirmed = true;
        }

        return confirmed;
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
    /// <param name="member">What the refusal is about, one of <see cref="PairingRefusals"/>, or <see langword="null"/>. The metadata carries it.</param>
    /// <returns>The receipt.</returns>
    internal static RequestReceipt Refuse(TransferVocabulary words, Guid requestId, RequestCode code, string message, string? field = null,
        string? next = null, string? member = null) =>
        Head(words, requestId, RequestOutcome.Rejected) with
        {
            Code = code,
            Message = message,
            Field = field,
            Next = next,
            Failure = ToolFailure.Create(code.Failure(), message, WriteOutcome.Rejected, member)
        };

    /// <summary>
    /// Builds the receipt of a refusal from a failure that the permission step or the classifier of the module gave a kind.
    /// </summary>
    /// <param name="words">The words of the fetch or of the publish.</param>
    /// <param name="requestId">The ID of the request.</param>
    /// <param name="failure">The classified failure.</param>
    /// <param name="cause">The exception behind it, for the log.</param>
    /// <returns>The receipt. A refusal whose write is unsettled says how to go on.</returns>
    internal static RequestReceipt Refuse(TransferVocabulary words, Guid requestId, ToolFailure failure, Exception? cause)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(failure);
        var outcome = (failure.WriteOutcome ?? WriteOutcome.Rejected).ToRequestOutcome();
        bool unsettled = outcome == RequestOutcome.Unknown;
        return Head(words, requestId, outcome) with
        {
            Code = failure.Failure.ToRequestCode(),
            Retry = unsettled ? RequestRetry.Refresh : null,
            Message = failure.Message,
            Next = unsettled ? words.AfterStop : null,
            Failure = failure,
            Cause = cause
        };
    }

    /// <summary>
    /// Classifies what stopped a run.
    /// </summary>
    /// <remarks>
    /// The invocation of the module classifies it. So it gets the kind, the message and the write outcome that it
    /// would have got had the tool thrown it, and no second policy exists for a run.
    /// </remarks>
    /// <param name="transfer">What the run reports.</param>
    /// <returns>The classified failure, or <see langword="null"/> for a run that reached its end.</returns>
    /// <exception cref="Exception">What stopped the run is a failure that the module does not know. It leaves as the exception it is.</exception>
    internal static ModuleResult<IndexTransfer>.Failed? Stopped(IndexTransfer transfer)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        if (transfer.Stopped is not { } stopped)
        {
            return null;
        }

        ModuleResult<IndexTransfer>.Failed? failed = IndexToolEnvelope.Invocation.Recognize<IndexTransfer>(stopped, writes: true);
        if (failed is null)
        {
            ExceptionDispatchInfo.Throw(stopped);
        }

        return failed;
    }

    private static string FateOf(TransferVocabulary words, TransferFate fate) => fate switch
    {
        TransferFate.Done => words.Done,
        TransferFate.AlreadyThere => AlreadyThere,
        TransferFate.Left => Left,
        TransferFate.Unconfirmed => Unconfirmed,
        _ => throw new ArgumentOutOfRangeException(nameof(fate))
    };

    // One line such as "Sent 1 folder, 2 documents and 1 dossier. Not confirmed: 1 document. Left 1 dossier."
    private static string Difference(TransferVocabulary words, IReadOnlyList<TransferStep> steps)
    {
        string done = TransferWords.Count(steps.Where(step => step.Fate == TransferFate.Done));
        string there = TransferWords.Count(steps.Where(step => step.Fate == TransferFate.AlreadyThere));
        string unconfirmed = TransferWords.Count(steps.Where(step => step.Fate == TransferFate.Unconfirmed));
        string left = TransferWords.Count(steps.Where(step => step.Fate == TransferFate.Left));
        var line = new StringBuilder(done.Length == 0 ? $"{words.Did} nothing." : $"{words.Did} {done}.");
        if (there.Length > 0)
        {
            line.Append(" Already there: ").Append(there).Append('.');
        }

        if (unconfirmed.Length > 0)
        {
            line.Append(" Not confirmed: ").Append(unconfirmed).Append('.');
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
}
