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
public sealed class SqliteFindingIssuePublicationStorage(ReviewsUnitOfWork unitOfWork) : IFindingIssuePublicationStorage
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

            ReviewWriteScope.RequireFinding(db, command.WorkspaceId, command.FindingId, command.RevisionId, cancellationToken);
            if (db.IssuePublicationStore.HasActiveClaim(command.FindingId, cancellationToken))
            {
                throw new ReviewConflictException("This Finding already has an issue or an unresolved publication attempt. Check the Finding and repository.");
            }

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
            if (row.Status == FindingIssueStatus.Opened)
            {
                // An opened receipt is final. A late or repeated completion must not replace it.
                return new(IssuePublicationRowMapper.ToReceipt(row), HasWrite: false);
            }

            IssuePublicationRowMapper.Apply(receipt, row);
            return new(receipt, HasWrite: true);
        }, UncertainCompletion, cancellationToken);
    }

    private static FindingIssueReceipt? FindReplay(FindingIssuePublicationRow? row, OpenFindingIssue command, ProviderRepositoryDto repository)
    {
        if (row is null)
        {
            return null;
        }

        FindingIssueReceipt retained = IssuePublicationRowMapper.ToReceipt(row);
        if (!Matches(repository) && (OriginalDestination(retained, repository) is not { } original || !Matches(original)))
        {
            throw new ReviewConflictException("The issue operation key already belongs to a different issue.");
        }

        return retained.Status == FindingIssueStatus.Rejected ? null : retained;

        bool Matches(ProviderRepositoryDto destination) =>
            row.RequestFingerprint.AsSpan().SequenceEqual(RegistrationFingerprint.ForIssue(command, destination));
    }

    private static ProviderRepositoryDto? OriginalDestination(FindingIssueReceipt receipt, ProviderRepositoryDto current)
    {
        if (receipt.Issue is { } issue)
        {
            return issue.Repository.Provider == current.Provider && issue.Repository.NativeRepositoryId == current.NativeRepositoryId
                ? issue.Repository : null;
        }

        // A pre-transfer claim without an issue number keeps the verified repository URL. The canonical
        // GitHub owner comes from that URL, and a verified pin can only refresh the same native repository.
        if (current.Provider == "github"
            && receipt.RepositoryUrl is { IsAbsoluteUri: true, Scheme: "https", Host: "github.com", IsDefaultPort: true, UserInfo.Length: 0 } url
            && url.AbsolutePath.Trim('/').Split('/') is [var owner, _])
        {
            return current with { Organization = "https://github.com/" + owner.ToLowerInvariant() };
        }

        return null;
    }
}
