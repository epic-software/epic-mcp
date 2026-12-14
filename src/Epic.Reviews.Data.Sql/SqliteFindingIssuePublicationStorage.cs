using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Retains the attempts to open an issue in SQLite.
/// </summary>
/// <remarks>
/// Dispatch ownership is committed before any network access, so a restart cannot replay a provider write
/// that was never acknowledged. Both writes hold the SQLite writer lock from their first read. An uncertain claim reserves the Finding until its outcome is known. A definitive refusal releases it.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
/// <param name="policy">Decides whether retained work can be replayed or dispatched again.</param>
public sealed class SqliteFindingIssuePublicationStorage(ReviewsUnitOfWork unitOfWork, PublicationPolicy policy) : IFindingIssuePublicationStorage
{
    private const string ClaimedMessage = "Opening the issue may still be in progress or may have completed. Check the repository before opening another issue.";
    private const string UncertainClaim = "The issue claim outcome is uncertain. Check the repository before trying again with the same operation key.";
    private const string UncertainCompletion = "The issue outcome may not have been recorded. Check the repository before trying again with the same operation key.";

    /// <inheritdoc />
    public Task<FindingIssueReceipt?> FindReplayAsync(OpenFindingIssue command, ProviderRepositoryDto repository, CancellationToken cancellationToken) =>
        unitOfWork.ReadAsync<FindingIssueReceipt?>(
            db =>
            {
                FindingIssuePublicationRow? row = db.IssuePublicationStore.Find(command.OperationKey, cancellationToken);
                return FindReplay(row, command, repository);
            },
            cancellationToken);

    /// <inheritdoc />
    public Task<FindingIssueClaim> ClaimAsync(OpenFindingIssue command, ProviderRepositoryDto repository, CancellationToken cancellationToken, Uri? repositoryUrl = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        return unitOfWork.WriteAsync<FindingIssueClaim>(db =>
        {
            FindingIssuePublicationRow? row = db.IssuePublicationStore.Find(command.OperationKey, cancellationToken);
            if (FindReplay(row, command, repository) is { } retained)
            {
                return new(new FindingIssueClaim(false, retained), HasWrite: false);
            }

            PublicationPolicy.RequireUnclaimedIssue(db.IssuePublicationStore.HasActiveClaim(command.FindingId, cancellationToken));

            var receipt = new FindingIssueReceipt(
                command.OperationKey,
                command.FindingId,
                command.RevisionId,
                command.Title,
                command.Body,
                command.ConfirmedVisibility,
                FindingIssueStatus.Uncertain,
                Issue: null,
                ClaimedMessage,
                OpenedAt: null,
                RepositoryUrl: repositoryUrl);
            byte[] fingerprint = RegistrationFingerprint.ForIssue(command, repository);
            if (row is null)
            {
                db.IssuePublicationStore.Add(receipt, fingerprint);
            }
            else
            {
                row.RequestFingerprint = fingerprint;
                IssuePublicationRowMapper.Apply(receipt, row);
            }

            return new(new FindingIssueClaim(true, receipt), HasWrite: true);
        }, UncertainClaim, cancellationToken);
    }

    /// <inheritdoc />
    public Task<FindingIssueReceipt> CompleteAsync(FindingIssueReceipt receipt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return unitOfWork.WriteAsync<FindingIssueReceipt>(db =>
        {
            FindingIssuePublicationRow row = db.IssuePublicationStore.Find(receipt.OperationKey, cancellationToken)
                ?? throw new InvalidDataException("The issue publication claim is missing.");
            if (PublicationPolicy.IsFinal(row.Status))
            {
                // An opened receipt is final. A late or repeated completion must not replace it.
                return new(IssuePublicationRowMapper.ToReceipt(row), HasWrite: false);
            }

            IssuePublicationRowMapper.Apply(receipt, row);
            return new(receipt, HasWrite: true);
        }, UncertainCompletion, cancellationToken);
    }

    private FindingIssueReceipt? FindReplay(FindingIssuePublicationRow? row, OpenFindingIssue command, ProviderRepositoryDto repository) =>
        row is null ? null : policy.ReplayIssue(command, repository, IssuePublicationRowMapper.ToReceipt(row), row.RequestFingerprint);
}
