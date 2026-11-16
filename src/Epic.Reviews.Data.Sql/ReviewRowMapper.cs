using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Domain.PullRequests;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Converts between the timestamp columns and the instant with offset they store.
/// </summary>
internal static class StoredInstant
{
    /// <summary>
    /// Reads the UTC ticks column of an instant.
    /// </summary>
    /// <param name="value">The instant.</param>
    /// <returns>100-nanosecond ticks since 0001-01-01 in UTC.</returns>
    internal static long Ticks(DateTimeOffset value) => value.UtcTicks;

    /// <summary>
    /// Reads the offset column of an instant.
    /// </summary>
    /// <param name="value">The instant.</param>
    /// <returns>The offset from UTC in whole minutes.</returns>
    internal static short OffsetMinutes(DateTimeOffset value) => (short)value.Offset.TotalMinutes;

    /// <summary>
    /// Restores an instant with its original offset from its two columns.
    /// </summary>
    /// <param name="utcTicks">The UTC ticks column.</param>
    /// <param name="offsetMinutes">The offset column.</param>
    /// <returns>The instant in its original offset.</returns>
    internal static DateTimeOffset Read(long utcTicks, short offsetMinutes) =>
        new DateTimeOffset(utcTicks, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(offsetMinutes));
}

/// <summary>
/// Maps review rows to validated domain state and domain state to rows.
/// </summary>
/// <remarks>
/// Reading always goes through the validating constructors and rehydration entry points of the domain, so a
/// row that breaks a rule is reported as <see cref="InvalidDataException"/> and never becomes domain state.
/// </remarks>
internal static class ReviewRowMapper
{
    /// <summary>
    /// Writes an evidence revision as a row of one catalog repository.
    /// </summary>
    /// <param name="repositoryId">The catalog repository that owns the row.</param>
    /// <param name="revision">The immutable evidence.</param>
    /// <returns>A new row with the documents, the digest and the summary columns.</returns>
    internal static ContentRevisionRow ToRow(string repositoryId, ConcernContentRevision revision) => new()
    {
        RepositoryId = repositoryId,
        RevisionId = revision.Reference.RevisionId.Value,
        RepositoryKey = revision.Reference.Scope.RepositoryKey.Value,
        ReferenceJson = StoredDocuments.Write(revision.Reference),
        EvidenceSchemaVersion = revision.SchemaVersion,
        ContentJson = StoredDocuments.Write(revision.Content),
        BlockMetadata = revision.BlockMetadata,
        DigestSha256 = revision.Digest,
        ReportBytes = revision.GetReportBytes(),
        Title = revision.Content.Title,
        ShortDescription = revision.Content.ShortDescription,
        Severity = revision.Content.Severity.Value
    };

    /// <summary>
    /// Rebuilds an evidence revision and verifies it against the stored digest and summary columns.
    /// </summary>
    /// <param name="row">The stored row.</param>
    /// <returns>The verified revision.</returns>
    /// <exception cref="InvalidDataException">The row breaks an evidence rule, or its columns disagree with its documents.</exception>
    /// <exception cref="System.Text.Json.JsonException">A stored document is not JSON of the expected shape.</exception>
    internal static ConcernContentRevision ToRevision(ContentRevisionRow row)
    {
        try
        {
            RevisionReference reference = StoredDocuments.Read<RevisionReference>(row.ReferenceJson);
            ConcernContent content = StoredDocuments.Read<ConcernContent>(row.ContentJson);
            var revision = new ConcernContentRevision(reference, row.EvidenceSchemaVersion, content, row.ReportBytes, row.BlockMetadata);
            bool intact = revision.Digest == row.DigestSha256
                && reference.RevisionId.Value == row.RevisionId
                && reference.Scope.RepositoryKey.Value == row.RepositoryKey
                && content.Title == row.Title
                && content.ShortDescription == row.ShortDescription
                && content.Severity.Value == row.Severity;
            return intact ? revision : throw new InvalidDataException("Stored revision differs from retained evidence.");
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("Stored revision violates the evidence contract.", error);
        }
    }

    /// <summary>
    /// Writes a Finding as a row with its notes in authored order.
    /// </summary>
    /// <param name="finding">The aggregate.</param>
    /// <param name="repositoryId">The catalog repository that owns the Finding.</param>
    /// <param name="pullRequestId">The retained pull request row to link, or null.</param>
    /// <returns>A new row. The revision rows are admitted separately.</returns>
    internal static FindingRow ToRow(DomainFinding finding, string repositoryId, string? pullRequestId)
    {
        var row = new FindingRow
        {
            FindingId = finding.Id.Value,
            OwnerReference = finding.Owner.Value,
            SourceFlagId = finding.Origin.FlagId?.Value ?? FindingRow.NoSourceFlag,
            RepositoryId = repositoryId,
            InitialRevisionId = finding.InitialContentRevisionId.RevisionId.Value,
            CurrentRevisionId = finding.CurrentContentRevisionId.RevisionId.Value,
            CreatedUtcTicks = StoredInstant.Ticks(finding.CreatedAt),
            CreatedOffsetMinutes = StoredInstant.OffsetMinutes(finding.CreatedAt),
            UpdatedUtcTicks = StoredInstant.Ticks(finding.UpdatedAt),
            UpdatedOffsetMinutes = StoredInstant.OffsetMinutes(finding.UpdatedAt),
            PullRequestId = pullRequestId
        };
        var ordinal = 0;
        foreach (Note note in finding.Notes)
        {
            row.Notes.Add(new FindingNoteRow
            {
                FindingId = row.FindingId,
                NoteId = note.Id.Value,
                Ordinal = ordinal++,
                Body = note.Body,
                CreatedAt = note.CreatedAt,
                UpdatedAt = note.UpdatedAt,
                PlacementJson = note.Placement is { } placement ? StoredDocuments.Write(placement) : null
            });
        }

        return row;
    }

    /// <summary>
    /// Rebuilds a Finding from its row, both revisions and its notes.
    /// </summary>
    /// <param name="row">The stored row with its revisions and notes loaded.</param>
    /// <returns>The validated aggregate.</returns>
    /// <exception cref="InvalidDataException">The stored state breaks a rule of the aggregate or of its evidence.</exception>
    /// <exception cref="InvalidOperationException">The revisions of the row were not loaded.</exception>
    internal static DomainFinding ToFinding(FindingRow row)
    {
        ConcernContentRevision initial = ToRevision(row.InitialRevision ?? throw NotLoaded(nameof(FindingRow.InitialRevision)));
        ConcernContentRevision current = row.CurrentRevisionId == row.InitialRevisionId
            ? initial
            : ToRevision(row.CurrentRevision ?? throw NotLoaded(nameof(FindingRow.CurrentRevision)));
        try
        {
            var id = new FindingId(row.FindingId);
            Note[] notes = row.Notes.OrderBy(note => note.Ordinal).Select(note => DomainFinding.RestoreNote(
                id,
                new NoteId(note.NoteId),
                note.Body,
                note.CreatedAt,
                note.UpdatedAt,
                note.PlacementJson is null ? null : StoredDocuments.Read<CodeReference>(note.PlacementJson))).ToArray();
            return DomainFinding.Rehydrate(
                id,
                new OwnerReference(row.OwnerReference),
                row.SourceFlagId == FindingRow.NoSourceFlag ? null : new FlagId(row.SourceFlagId),
                initial,
                current,
                StoredInstant.Read(row.CreatedUtcTicks, row.CreatedOffsetMinutes),
                StoredInstant.Read(row.UpdatedUtcTicks, row.UpdatedOffsetMinutes),
                notes);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("Stored Finding breaks the rules of its aggregate.", error);
        }
    }

    /// <summary>
    /// Writes a Flag as a row.
    /// </summary>
    /// <param name="flag">The aggregate.</param>
    /// <param name="repositoryId">The catalog repository the Flag is raised in.</param>
    /// <returns>A new row. The revision row and the decision row are written separately.</returns>
    internal static FlagRow ToRow(Flag flag, string repositoryId) => new()
    {
        FlagId = flag.Id.Value,
        OwnerReference = flag.Owner.Value,
        State = flag.State.ToString(),
        RaisedBy = flag.RaisedBy,
        RaisedUtcTicks = StoredInstant.Ticks(flag.RaisedAt),
        RaisedOffsetMinutes = StoredInstant.OffsetMinutes(flag.RaisedAt),
        RepositoryId = repositoryId,
        RevisionId = flag.DraftContentRevisionId.RevisionId.Value
    };

    /// <summary>
    /// Writes the verdict of a decided Flag as a row tied to the revision that was reviewed.
    /// </summary>
    /// <param name="decision">The verdict.</param>
    /// <param name="flag">The stored Flag the verdict belongs to.</param>
    /// <returns>A new decision row.</returns>
    internal static FlagDecisionRow ToRow(FlagDecision decision, FlagRow flag) => new()
    {
        FlagId = flag.FlagId,
        RepositoryId = flag.RepositoryId,
        ReviewedRevisionId = flag.RevisionId,
        FindingInitialRevisionId = decision.AcceptedContentRevisionId?.RevisionId.Value,
        Outcome = decision.FindingId is null ? FlagDecisionRow.Dismissed : FlagDecisionRow.Accepted,
        OperationKey = decision.OperationKey.Value,
        DecidedBy = decision.DecidedBy,
        DecidedUtcTicks = StoredInstant.Ticks(decision.DecidedAt),
        DecidedOffsetMinutes = StoredInstant.OffsetMinutes(decision.DecidedAt),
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
        ConcernContentRevision revision = ToRevision(row.Revision ?? throw NotLoaded(nameof(FlagRow.Revision)));
        if (!Enum.TryParse(row.State, out FlagState state) || state.ToString() != row.State)
        {
            throw new InvalidDataException("Stored Flag state is invalid.");
        }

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
                StoredInstant.Read(row.RaisedUtcTicks, row.RaisedOffsetMinutes),
                row.RaisedBy,
                state,
                decision is null ? null : new OperationKey(decision.OperationKey),
                decision?.DecidedBy,
                decision is null ? null : StoredInstant.Read(decision.DecidedUtcTicks, decision.DecidedOffsetMinutes),
                decision?.FindingId is { } findingId ? new FindingId(findingId) : null,
                decision?.Reason);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("Stored Flag breaks the rules of its aggregate.", error);
        }
    }

    /// <summary>
    /// Writes a first observation of a pull request as a row.
    /// </summary>
    /// <param name="pullRequest">The observation.</param>
    /// <param name="repositoryId">The catalog repository the observation is retained for.</param>
    /// <param name="pullRequestId">The local identity of the new row.</param>
    /// <returns>A new row.</returns>
    internal static PullRequestRow ToRow(PullRequest pullRequest, string repositoryId, string pullRequestId)
    {
        var row = new PullRequestRow
        {
            PullRequestId = pullRequestId,
            RepositoryId = repositoryId,
            ProviderPrKey = pullRequest.Reference,
            Provider = pullRequest.TargetRepository.Provider,
            ProviderOrganization = pullRequest.TargetRepository.Organization,
            NativeRepositoryId = pullRequest.TargetRepository.NativeRepositoryId,
            Number = pullRequest.Number,
            ObservedAtUtc = pullRequest.ObservedAtUtc
        };
        Apply(pullRequest, row);
        return row;
    }

    /// <summary>
    /// Copies the observed facts that a newer observation may change onto a row.
    /// </summary>
    /// <param name="pullRequest">The pull request after the observation was applied.</param>
    /// <param name="row">The row to update.</param>
    internal static void Apply(PullRequest pullRequest, PullRequestRow row)
    {
        row.ExternalReference = pullRequest.ExternalReference;
        row.SourceRepository = pullRequest.SourceRepository is { } source ? StoredDocuments.Write(source) : null;
        row.SourceRefName = pullRequest.SourceRefName;
        row.TargetRefName = pullRequest.TargetRefName;
        row.Title = pullRequest.Title;
        row.Status = pullRequest.Status;
        row.IsDraft = pullRequest.IsDraft;
        row.CreatedBy = pullRequest.CreatedBy;
        row.CreatedAtUtc = pullRequest.CreatedAtUtc;
        row.ClosedAtUtc = pullRequest.ClosedAtUtc;
        row.WebUrl = pullRequest.WebUrl?.AbsoluteUri;
        row.ObservedAtUtc = pullRequest.ObservedAtUtc;
    }

    /// <summary>
    /// Rebuilds a retained pull request observation.
    /// </summary>
    /// <param name="row">The stored row.</param>
    /// <returns>The validated observation.</returns>
    /// <exception cref="InvalidDataException">The row breaks a rule of the observation.</exception>
    internal static PullRequest ToPullRequest(PullRequestRow row)
    {
        try
        {
            return new PullRequest(
                targetRepository: new PullRequestRepository(row.Provider, row.ProviderOrganization, row.NativeRepositoryId),
                number: row.Number,
                externalReference: row.ExternalReference,
                sourceRepository: row.SourceRepository is null ? null : StoredDocuments.Read<PullRequestRepository>(row.SourceRepository),
                sourceRefName: row.SourceRefName,
                targetRefName: row.TargetRefName,
                title: row.Title,
                status: row.Status,
                isDraft: row.IsDraft,
                createdBy: row.CreatedBy,
                createdAtUtc: row.CreatedAtUtc,
                closedAtUtc: row.ClosedAtUtc,
                webUrl: row.WebUrl is null ? null : new Uri(row.WebUrl),
                observedAtUtc: row.ObservedAtUtc);
        }
        catch (Exception error) when (error is ArgumentException or UriFormatException)
        {
            throw new InvalidDataException("Stored pull request breaks the rules of its observation.", error);
        }
    }

    private static InvalidOperationException NotLoaded(string navigation) =>
        new($"The {navigation} of the row was not loaded.");
}
