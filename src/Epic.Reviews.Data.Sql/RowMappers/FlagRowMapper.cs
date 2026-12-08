using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;

namespace Epic.Reviews.Data.Sql.RowMappers;

/// <summary>
/// Maps Flags and their verdicts to rows and rows back to validated Flags.
/// </summary>
/// <remarks>
/// Reading goes through the rehydration entry point of the aggregate, so a row that breaks a rule is reported
/// as <see cref="InvalidDataException"/> and never becomes domain state. The functions are pure and safe from
/// any thread.
/// </remarks>
internal static class FlagRowMapper
{
    /// <summary>
    /// Writes a Flag as a row.
    /// </summary>
    /// <param name="flag">The aggregate.</param>
    /// <param name="repositoryId">The stored identity of the catalog repository the Flag is raised in.</param>
    /// <returns>A new row. The revision row and the decision row are written separately.</returns>
    internal static FlagRow ToRow(Flag flag, Guid repositoryId) => new()
    {
        FlagId = flag.Id.Value,
        OwnerReference = flag.Owner.Value,
        State = StoredFlagState.Write(flag.State),
        RaisedBy = flag.RaisedBy,
        SourceBranch = flag.Source is { } source ? source.Branch ?? "" : null,
        SourceCommit = flag.Source?.Commit,
        SourceHostedRepositoryJson = flag.Source?.HostedRepository is { } hosted ? StoredDocuments.Write(hosted) : null,
        RaisedUtc = flag.RaisedAt.UtcDateTime,
        RepositoryId = repositoryId,
        RevisionId = flag.DraftContentRevisionId.RevisionId.Value
    };

    /// <summary>
    /// Writes the verdict of a decided Flag as a row tied to the revision that was reviewed.
    /// </summary>
    /// <param name="decision">The verdict.</param>
    /// <param name="flag">The stored Flag the verdict belongs to.</param>
    /// <returns>A new decision row.</returns>
    internal static FlagDecisionRow ToDecisionRow(FlagDecision decision, FlagRow flag) => new()
    {
        FlagId = flag.FlagId,
        RepositoryId = flag.RepositoryId,
        ReviewedRevisionId = flag.RevisionId,
        FindingInitialRevisionId = decision.AcceptedContentRevisionId?.RevisionId.Value,
        Outcome = decision.FindingId is null ? FlagDecisionRow.Dismissed : FlagDecisionRow.Accepted,
        OperationKey = decision.OperationKey.Value,
        DecidedBy = decision.DecidedBy,
        DecidedUtc = decision.DecidedAt.UtcDateTime,
        FindingId = decision.FindingId?.Value,
        AcceptedRevisionJson = decision.AcceptedContentRevisionId is { } accepted ? StoredDocuments.Write(accepted) : null,
        Reason = decision.Reason
    };

    /// <summary>
    /// Rebuilds a Flag from its row, its evidence revision and its verdict.
    /// </summary>
    /// <param name="row">The stored row with its revision loaded, and its decision when it has one.</param>
    /// <returns>The validated aggregate.</returns>
    /// <exception cref="InvalidDataException">The stored state breaks a rule of the aggregate or of its evidence.</exception>
    /// <exception cref="InvalidOperationException">The revision of the row was not loaded.</exception>
    internal static Flag ToFlag(FlagRow row)
    {
        ConcernContentRevision revision = RevisionRowMapper.ToRevision(LoadedNavigation.Require(row.Revision, nameof(FlagRow.Revision)));
        FlagState state = StoredFlagState.Read(row.State);
        FlagDecisionRow? decision = row.Decision;
        try
        {
            if (decision?.AcceptedRevisionJson is { } accepted && StoredDocuments.Read<RevisionReference>(accepted) != revision.Reference)
            {
                throw new InvalidDataException("Stored Flag decision names another revision than the Flag.");
            }

            return Flag.Rehydrate(
                new FlagId(row.FlagId),
                new OwnerReference(row.OwnerReference),
                revision,
                row.RaisedUtc,
                row.RaisedBy,
                ReadSource(row.SourceBranch, row.SourceCommit, row.SourceHostedRepositoryJson),
                state,
                decision is null ? null : new OperationKey(decision.OperationKey),
                decision?.DecidedBy,
                decision is null ? null : decision.DecidedUtc,
                decision?.FindingId is { } findingId ? new FindingId(findingId) : null,
                decision?.Reason);
        }
        catch (Exception error) when (error is ReviewRuleException or ArgumentException)
        {
            throw new InvalidDataException("Stored Flag breaks the rules of its aggregate.", error);
        }
    }

    /// <summary>
    /// Reads the required local provenance independently of the optional hosted document.
    /// </summary>
    /// <exception cref="InvalidDataException">The recorded branch or commit is incomplete or invalid.</exception>
    internal static FlagSource? ReadLocalSource(string? branch, string? commit) =>
        ReadSource(branch, commit, hostedRepositoryJson: null);

    /// <summary>
    /// Decodes the hosted document, leaving the caller to choose how to handle damaged storage.
    /// </summary>
    /// <exception cref="InvalidDataException">The stored observation breaks a domain invariant.</exception>
    /// <exception cref="System.Text.Json.JsonException">The stored observation is malformed.</exception>
    internal static FlagHostedRepository? ReadHostedRepository(string? hostedRepositoryJson, string commit)
    {
        FlagHostedRepository? hosted = hostedRepositoryJson is null ? null : StoredDocuments.Read<FlagHostedRepository>(hostedRepositoryJson);
        if (hosted?.CommitUrl is { } url && FlagHostedRepository.CommitUrlFor(hosted.ServiceUrl, url, commit) is null)
        {
            throw new InvalidDataException("Stored Flag link names a different commit than its recorded source.");
        }

        return hosted;
    }

    /// <summary>
    /// Decodes the retained aggregate source with strict storage validation.
    /// </summary>
    /// <param name="branch">The stored branch, empty when unknown, or null for a legacy Flag.</param>
    /// <param name="commit">The stored commit or null for a legacy Flag.</param>
    /// <param name="hostedRepositoryJson">The hosted observation when loading the aggregate, if one was recorded.</param>
    /// <returns>The recorded source, or null when the Flag predates source capture.</returns>
    /// <exception cref="InvalidDataException">The recorded source is incomplete or invalid.</exception>
    /// <exception cref="System.Text.Json.JsonException">The stored hosted observation is malformed.</exception>
    private static FlagSource? ReadSource(string? branch, string? commit, string? hostedRepositoryJson)
    {
        if (branch is null && commit is null && hostedRepositoryJson is null)
        {
            return null;
        }

        if (branch is null || commit is null)
        {
            throw new InvalidDataException("Stored Flag has incomplete source provenance.");
        }

        try
        {
            FlagHostedRepository? hosted = ReadHostedRepository(hostedRepositoryJson, commit);
            return new FlagSource(branch.Length == 0 ? null : branch, commit, hosted);
        }
        catch (Exception error) when (error is ReviewRuleException or ArgumentException)
        {
            throw new InvalidDataException("Stored Flag has invalid source provenance.", error);
        }
    }
}
