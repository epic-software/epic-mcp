using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews;

/// <summary>
/// Owns terminal decision and replay policy while storage keeps the transaction open.
/// </summary>
public sealed class FlagDecisionService(IFlagDecisionStorageService storage, TimeProvider clock) : IFlagDecisionService
{
    private const string DecisionOperationPrefix = "flag-decision:";

    /// <inheritdoc/>
    public async Task<FlagDecisionReceipt> DecideAsync(DecideFlag command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.WorkspaceId == Guid.Empty)
        {
            throw new ReviewValidationException("A workspace ID is required.");
        }

        if (!Enum.IsDefined(command.Verdict))
        {
            throw new ReviewValidationException("Choose Accepted or Dismissed.");
        }

        if (string.IsNullOrWhiteSpace(command.ExpectedRevisionId))
        {
            throw new ReviewValidationException("The reviewed evidence revision is required.");
        }

        if (string.IsNullOrWhiteSpace(command.DecidedBy))
        {
            throw new ReviewValidationException("Decision attribution is required.");
        }

        FlagId identity = ReviewAdmission.Admit(() => new FlagId(command.FlagId));
        await using IFlagDecisionTransaction transaction = await storage.BeginAsync(command.WorkspaceId, identity, cancellationToken);
        Flag flag = transaction.Flag;
        if (!string.Equals(flag.DraftContentRevisionId.RevisionId.Value, command.ExpectedRevisionId, StringComparison.Ordinal))
        {
            throw new ReviewConflictException("The Flag evidence changed. Reload and review its current revision before deciding.");
        }

        if (flag.Decision is { } previous)
        {
            FlagDecisionReceipt receipt = ReviewMapping.Receipt(flag.Id.Value, previous);
            if (receipt.Verdict != command.Verdict)
            {
                throw new FlagDecisionConflictException(command.FlagId);
            }

            return receipt;
        }

        var operation = new OperationKey(DecisionOperationPrefix + flag.Id.Value);
        DateTimeOffset now = clock.GetUtcNow();
        (Flag decided, DomainFinding? finding) = ReviewAdmission.Admit(() => Decide(flag, command, operation, now));
        await transaction.CommitAsync(decided, finding, cancellationToken);
        FlagDecision decision = decided.Decision
            ?? throw new InvalidOperationException("A decided Flag carries its decision.");
        return ReviewMapping.Receipt(decided.Id.Value, decision);
    }

    // A decision time before the raising time is the one rule the aggregate can still refuse here.
    private static (Flag Decided, DomainFinding? Finding) Decide(Flag flag, DecideFlag command, OperationKey operation, DateTimeOffset now)
    {
        if (command.Verdict != FlagVerdict.Accepted)
        {
            return (flag.Dismiss(operation, command.DecidedBy, now), null);
        }

        var findingId = new FindingId(Guid.NewGuid().ToString("N"));
        FlagAcceptance acceptance = flag.Accept(findingId, operation, command.DecidedBy, now);
        return (acceptance.Flag, acceptance.InitialFinding);
    }
}

/// <summary>
/// Keeps membership and concurrent decisions inside the same storage transaction.
/// </summary>
public interface IFlagDecisionStorageService
{
    /// <summary>
    /// Serializes competing writers before admitting a workspace-scoped Flag.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repository scope admits the Flag.</param>
    /// <param name="flagId">The caller-selected Flag identity.</param>
    /// <param name="cancellationToken">
    /// Cancels before writer acquisition starts, and cancels admission. An adapter may be unable to cancel
    /// the wait for the writer itself.
    /// </param>
    /// <returns>A transaction the caller must dispose, including on an identical decision replay.</returns>
    /// <exception cref="FlagNotFoundException">No matching Flag belongs to the selected workspace.</exception>
    Task<IFlagDecisionTransaction> BeginAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken);
}

/// <summary>
/// Persists domain outputs atomically and rolls back when disposed before commit.
/// </summary>
public interface IFlagDecisionTransaction : IAsyncDisposable
{
    /// <summary>
    /// Exposes validated evidence loaded under the transaction's membership check.
    /// </summary>
    Flag Flag { get; }
    /// <summary>
    /// Commits the terminal Flag and its optional newly established Finding together.
    /// </summary>
    /// <param name="decided">The terminal Flag produced from this transaction's loaded aggregate.</param>
    /// <param name="finding">The newly accepted Finding, or null for dismissal.</param>
    /// <param name="cancellationToken">Cancels writes before commit; an acknowledged commit remains durable.</param>
    /// <returns>Completion after both outputs commit.</returns>
    /// <remarks>
    /// Supply outputs from one domain decision. A null Finding is valid for dismissal. After response
    /// loss or an uncertain commit, reconcile by repeating the same verdict through the decision service.
    /// Transaction instances are operation-scoped and must not be shared across concurrent calls.
    /// </remarks>
    Task CommitAsync(Flag decided, DomainFinding? finding, CancellationToken cancellationToken);
}
