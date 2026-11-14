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
    /// <inheritdoc/>
    public async Task<FlagDecisionReceipt> DecideAsync(DecideFlag command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.WorkspaceId == Guid.Empty)
        {
            throw new ArgumentException("A workspace ID is required.", nameof(command));
        }

        if (!Enum.IsDefined(command.Verdict))
        {
            throw new ArgumentOutOfRangeException(nameof(command));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(command.DecidedBy);
        var identity = new FlagId(command.FlagId);
        await using IFlagDecisionTransaction transaction = await storage.BeginAsync(command.WorkspaceId, identity, cancellationToken);
        Flag flag = transaction.Flag;
        if (flag.Decision is { } previous)
        {
            FlagDecisionReceipt receipt = ReviewMapping.Receipt(flag.Id.Value, previous);
            if (receipt.Verdict != command.Verdict)
            {
                throw new FlagDecisionConflictException(command.FlagId);
            }

            return receipt;
        }

        var operation = new OperationKey("flag-decision:" + flag.Id.Value);
        DateTimeOffset now = clock.GetUtcNow();
        Flag decided;
        DomainFinding? finding = null;
        if (command.Verdict == FlagVerdict.Accepted)
        {
            FlagAcceptance acceptance = flag.Accept(new(Guid.NewGuid().ToString("N")), operation, command.DecidedBy, now);
            decided = acceptance.Flag;
            finding = acceptance.InitialFinding;
        }
        else
        {
            decided = flag.Dismiss(operation, command.DecidedBy, now);
        }

        await transaction.CommitAsync(decided, finding, cancellationToken);
        return ReviewMapping.Receipt(decided.Id.Value, decided.Decision!);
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
    /// <param name="cancellationToken">Cancels admission and writer acquisition.</param>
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
