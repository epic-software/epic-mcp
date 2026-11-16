using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Flag;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql.RowMappers;

/// <summary>
/// Maps Findings to rows and rows back to validated Findings.
/// </summary>
/// <remarks>
/// Reading goes through the rehydration entry point of the aggregate, so a row that breaks a rule is reported
/// as <see cref="InvalidDataException"/> and never becomes domain state. The functions are pure and safe from
/// any thread.
/// </remarks>
internal static class FindingRowMapper
{
    /// <summary>
    /// Writes a Finding as a row with its notes in authored order.
    /// </summary>
    /// <param name="finding">The aggregate.</param>
    /// <param name="repositoryId">The stored identity of the catalog repository that owns the Finding.</param>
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
        int ordinal = 0;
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
    /// Rebuilds the two pinned revisions of a Finding.
    /// </summary>
    /// <param name="row">The stored row with both revisions loaded.</param>
    /// <returns>The verified initial and current revision. They are one instance while the Finding was never revised.</returns>
    /// <exception cref="InvalidDataException">A revision breaks an evidence rule.</exception>
    /// <exception cref="InvalidOperationException">The revisions of the row were not loaded.</exception>
    internal static (ConcernContentRevision Initial, ConcernContentRevision Current) ToRevisions(FindingRow row)
    {
        ConcernContentRevision initial = RevisionRowMapper.ToRevision(
            LoadedNavigation.Require(row.InitialRevision, nameof(FindingRow.InitialRevision)));
        ConcernContentRevision current = row.CurrentRevisionId == row.InitialRevisionId
            ? initial
            : RevisionRowMapper.ToRevision(LoadedNavigation.Require(row.CurrentRevision, nameof(FindingRow.CurrentRevision)));
        return (initial, current);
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
        (ConcernContentRevision initial, ConcernContentRevision current) = ToRevisions(row);
        try
        {
            var id = new FindingId(row.FindingId);
            Note[] notes = row.Notes
                .OrderBy(note => note.Ordinal)
                .Select(note => DomainFinding.RestoreNote(
                    id,
                    new NoteId(note.NoteId),
                    note.Body,
                    note.CreatedAt,
                    note.UpdatedAt,
                    note.PlacementJson is null ? null : StoredDocuments.Read<CodeReference>(note.PlacementJson)))
                .ToArray();
            return DomainFinding.Rehydrate(
                id,
                new OwnerReference(row.OwnerReference),
                row.HasSourceFlag ? new FlagId(row.SourceFlagId) : null,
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
}
