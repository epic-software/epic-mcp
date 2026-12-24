using System.Collections.Immutable;
using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework.Sessions;

/// <summary>
/// Serves the evidence port inside one operation context.
/// </summary>
/// <param name="db">The operation-owned context.</param>
public sealed class DesignerEvidenceSession(DbContext db) : IDesignerEvidenceWriter
{
    private readonly DesignerProcessesSession _processes = new(db);
    private readonly DesignerRequirementsSession _requirements = new(db);
    private readonly DesignerSourcesSession _sources = new(db);

    /// <inheritdoc />
    public async Task<ImplementationUpdate?> UpdateAsync(Guid workspaceId, Guid id, CancellationToken cancellationToken)
    {
        SavedUpdate? found = await WithBaseline(db.Set<UpdateRow>().Where(row => row.WorkspaceId == workspaceId && row.RequestId == id))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        CodeLocationRow[] locations = await db.Set<CodeLocationRow>().Where(row => row.ImplementationUpdateId == found.Update.Id)
            .OrderBy(row => row.Position).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return new(ToRecord(found), locations.Select(row =>
            new CodeLocation(row.GitRepositorySourceId, row.RelativePath, row.StartLine, row.EndLine, row.Excerpt,
                row.LastChangedCommit, row.Explanation, row.ArchiveEntryPath)).ToImmutableArray());
    }

    /// <inheritdoc />
    public async Task<AssessmentRecord[]> HistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        int? beforeSequence, int count, CancellationToken cancellationToken)
    {
        IQueryable<UpdateRow> updates = db.Set<UpdateRow>().Where(row => row.WorkspaceId == workspaceId && row.StepId == stepId &&
            row.RequirementId == requirementId && row.GitRepositorySourceId == sourceId && row.RefName == refName);
        if (beforeSequence is int before)
        {
            updates = updates.Where(row => row.Sequence < before);
        }

        SavedUpdate[] page = await WithBaseline(updates.OrderByDescending(row => row.Sequence).Take(count)).ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return page.Select(ToRecord).ToArray();
    }

    /// <summary>
    /// Reads the latest assessment for each active step requirement, source and ref.
    /// </summary>
    /// <param name="workspaceId">The workspace of the steps.</param>
    /// <param name="steps">The steps whose assessments are read.</param>
    /// <param name="requirementId">The one requirement to read them for, or null for every requirement of the steps.</param>
    /// <param name="most">The most assessments to read, those recorded last, or null for all of them.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The latest assessments, in no particular order.</returns>
    public async Task<AssessmentRecord[]> LatestUpdatesAsync(Guid workspaceId, Guid[] steps, string? requirementId, int? most,
        CancellationToken cancellationToken)
    {
        DbSet<UpdateRow> updates = db.Set<UpdateRow>();
        DbSet<StepRequirementRow> links = db.Set<StepRequirementRow>();
        IQueryable<UpdateRow> latest = updates.Where(row => row.WorkspaceId == workspaceId && steps.Contains(row.StepId)
            && (requirementId == null || row.RequirementId == requirementId)
            && links.Any(link => link.WorkspaceId == row.WorkspaceId && link.StepId == row.StepId
                && link.RequirementId == row.RequirementId && link.UnlinkedAtUtc == null) &&
            !updates.Any(next => next.WorkspaceId == row.WorkspaceId && next.StepId == row.StepId &&
                next.RequirementId == row.RequirementId && next.GitRepositorySourceId == row.GitRepositorySourceId &&
                next.RefName == row.RefName && next.Sequence > row.Sequence));
        if (most is { } count)
        {
            latest = latest.OrderByDescending(row => row.RecordedAtUtc).ThenBy(row => row.RequestId).Take(count);
        }

        SavedUpdate[] rows = await WithBaseline(latest).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(ToRecord).ToArray();
    }

    /// <inheritdoc />
    public void Append(ImplementationUpdate value)
    {
        AssessmentRecord record = value.Record;
        GitSourceBaseline baseline = record.Baseline;
        var storageId = Guid.NewGuid();
        db.Add(new UpdateRow
        {
            Id = storageId,
            RequestId = record.Id,
            WorkspaceId = record.WorkspaceId,
            StepId = record.StepId,
            RequirementId = record.RequirementId,
            GitRepositorySourceId = baseline.GitRepositorySourceId,
            RefName = baseline.RefName,
            ReviewedOrganization = record.SourceLabels.Organization,
            ReviewedLocator = record.SourceLabels.Locator,
            ReviewedRepositoryName = record.SourceLabels.RepositoryName,
            ReviewedRequirementDescription = record.ReviewedRequirementDescription,
            ReviewedStepDescription = record.ReviewedStepDescription,
            Assessment = record.Assessment,
            Summary = record.Summary,
            Gaps = record.Gaps,
            RecordedAtUtc = record.RecordedAtUtc,
            RecordedBy = record.RecordedBy,
            Sequence = record.Sequence,
            Fingerprint = record.Fingerprint
        });
        db.Add(new BaselineRow
        {
            ImplementationUpdateId = storageId,
            GitRepositorySourceId = baseline.GitRepositorySourceId,
            ScannedHeadCommit = baseline.ScannedHeadCommit,
            ScannedAtUtc = baseline.ScannedAtUtc
        });
        db.AddRange(value.Locations.Select((location, index) => new CodeLocationRow
        {
            ImplementationUpdateId = storageId,
            Position = index,
            GitRepositorySourceId = location.GitRepositorySourceId,
            RelativePath = location.RelativePath,
            StartLine = location.StartLine,
            EndLine = location.EndLine,
            Excerpt = location.Excerpt,
            LastChangedCommit = location.LastChangedCommit,
            Explanation = location.Explanation,
            ArchiveEntryPath = location.ArchiveEntryPath
        }));
    }

    /// <inheritdoc />
    public async Task<int> LeaveOutExcerptsAsync(Guid workspaceId, Guid id, int? position, CancellationToken cancellationToken)
    {
        CodeLocationRow[] rows = await (from location in db.Set<CodeLocationRow>().AsTracking()
                                        join update in db.Set<UpdateRow>() on location.ImplementationUpdateId equals update.Id
                                        where update.WorkspaceId == workspaceId && update.RequestId == id && location.Excerpt != null
                                            && (position == null || location.Position == position)
                                        select location).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        Array.ForEach(rows, row => db.Entry(row).Property(item => item.Excerpt).CurrentValue = null);
        return rows.Length;
    }

    /// <inheritdoc />
    public Task<ProcessStep?> FindStepAsync(Guid workspaceId, Guid stepId, CancellationToken cancellationToken) =>
        _processes.FindStepAsync(workspaceId, stepId, cancellationToken);

    /// <inheritdoc />
    public Task<Requirement?> RequirementAsync(Guid workspaceId, string id, CancellationToken cancellationToken) =>
        _requirements.RequirementAsync(workspaceId, id, cancellationToken);

    /// <inheritdoc />
    public Task<StepRequirement?> LinkAsync(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken) =>
        _requirements.LinkAsync(workspaceId, stepId, requirementId, cancellationToken);

    /// <inheritdoc />
    public Task<GitRepositorySource?> SourceAsync(Guid workspaceId, Guid id, CancellationToken cancellationToken) =>
        _sources.SourceAsync(workspaceId, id, cancellationToken);

    private IQueryable<SavedUpdate> WithBaseline(IQueryable<UpdateRow> updates) =>
        from update in updates
        join baseline in db.Set<BaselineRow>() on update.Id equals baseline.ImplementationUpdateId
        select new SavedUpdate(update, baseline);

    private static GitSourceBaseline ToBaseline(SavedUpdate row) => new(row.Baseline.GitRepositorySourceId, row.Update.RefName,
        row.Baseline.ScannedHeadCommit, row.Baseline.ScannedAtUtc);

    private static AssessmentRecord ToRecord(SavedUpdate row) =>
        new(row.Update.RequestId, row.Update.WorkspaceId, row.Update.StepId, row.Update.RequirementId, ToBaseline(row),
            new GitSourceLabels(row.Update.ReviewedOrganization, row.Update.ReviewedLocator, row.Update.ReviewedRepositoryName),
            row.Update.ReviewedRequirementDescription, row.Update.ReviewedStepDescription, row.Update.Assessment,
            row.Update.Summary, row.Update.Gaps, row.Update.RecordedAtUtc, row.Update.RecordedBy, row.Update.Sequence, row.Update.Fingerprint);

    private sealed record SavedUpdate(UpdateRow Update, BaselineRow Baseline);
}
