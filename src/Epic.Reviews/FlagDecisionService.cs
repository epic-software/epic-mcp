using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews;

/// <summary>
/// Decides against the evidence the reviewer saw and reconciles concurrent verdicts.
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
        Flag flag = await storage.LoadAsync(command.WorkspaceId, identity, cancellationToken);
        if (ReviewedReceipt(flag, command) is { } replay)
        {
            return replay;
        }

        var operation = new OperationKey(DecisionOperationPrefix + flag.Id.Value);
        (Flag decided, DomainFinding? finding) = ReviewAdmission.Admit(() => Decide(flag, command, operation, clock.GetUtcNow()));
        if (await storage.TryCommitAsync(command.WorkspaceId, decided, finding, cancellationToken))
        {
            return ReviewMapping.Receipt(flag.Id.Value, decided.Decision!);
        }

        Flag winner = await storage.LoadAsync(command.WorkspaceId, identity, cancellationToken);
        return ReviewedReceipt(winner, command) ?? throw new ReviewConflictException("The Flag changed. Reload its evidence before deciding.");
    }

    private static FlagDecisionReceipt? ReviewedReceipt(Flag flag, DecideFlag command)
    {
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

        return null;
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
/// Admits decisions within a workspace and atomically claims the reviewed revision.
/// </summary>
public interface IFlagDecisionStorageService
{
    /// <summary>
    /// Reads the current evidence and any retained verdict in the selected workspace.
    /// </summary>
    Task<Flag> LoadAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the verdict and optional Finding together if the selected revision is still raised.
    /// A lost race returns false so the application can reconcile the winning decision.
    /// </summary>
    Task<bool> TryCommitAsync(Guid workspaceId, Flag decided, DomainFinding? finding, CancellationToken cancellationToken);
}
