using System.Text;
using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Stores assessments that PCs checked at the provider. It asks no provider, so it holds the sender to every rule that
/// the model itself can check.
/// </summary>
/// <param name="store">The store of the evidence.</param>
/// <param name="hierarchy">Reads the flows of the scenario that the assessment names.</param>
/// <param name="catalog">The workspaces that the installation serves.</param>
/// <param name="clock">The clock that dates a recording.</param>
public sealed class DesignerEvidenceRecords(IDesignerStore<IDesignerEvidenceReader, IDesignerEvidenceWriter> store,
    IDesignerReadStore<IDesignerTraceReader> hierarchy, IWorkspaceCatalogQueryService catalog, TimeProvider clock) : IDesignerEvidenceRecords
{
    // The limit that a capture at the provider keeps to as well.
    private const int MaximumExcerptBytes = 1024 * 1024;

    // How far the clock of a PC may run ahead of the clock of this storage.
    private static readonly TimeSpan s_clockSkew = TimeSpan.FromMinutes(5);

    /// <inheritdoc />
    public async Task<ImplementationUpdateDetail> RecordAsync(CompleteImplementationUpdate update, string? author, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        Guid workspaceId = update.Update.WorkspaceId;
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        if (update.Update.PreviewId is not null)
        {
            throw new DesignerValidationException("A preview exists on the PC that made it only. Send the complete evidence.");
        }

        Assessment assessment = EvidenceAdmission.AssessmentOf(update.Update.Assessment);
        RecordImplementationUpdate request = RecordedText.Admit(EvidenceAdmission.Admit(update.Update, assessment));
        if (update.ScannedAtUtc > clock.GetUtcNow() + s_clockSkew)
        {
            throw new DesignerValidationException("The time of the scan is more than 5 minutes later than the clock of this host. Check the clock of " +
                "the PC that read the code, then read it again.");
        }

        string recordedBy = DesignerRules.Text(author, "Review author");
        CodeLocation[] locations = Complete(request, update.Code);
        string fingerprint = ImplementationUpdateFingerprint.Of(request, recordedBy);
        await hierarchy.ReadAsync(workspaceId, reader => RequireStepOfScenarioAsync(reader, update, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(workspaceId, async writer =>
        {
            UpdateAdmission current = await EvidenceAdmission.AdmitUpdateAsync(writer, request, cancellationToken).ConfigureAwait(false);
            if (current.Replay is { } retained)
            {
                return EvidenceAdmission.ReplayReceipt(retained, current, fingerprint);
            }

            GitRepositorySource source = current.Source;
            var record = new AssessmentRecord(request.UpdateId, workspaceId, request.StepId, request.RequirementId,
                new(source.Id, request.RefName, request.ScannedHeadCommit, update.ScannedAtUtc.ToUniversalTime()),
                new(source.ProviderOrganization, source.RepositoryLocator, source.RepositoryName), current.Requirement.Description,
                current.Step.Description, assessment, request.Summary, request.Gaps, clock.GetUtcNow(), recordedBy, current.Sequence, fingerprint);
            var complete = new ImplementationUpdate(record, [.. locations]);
            complete.Validate();
            writer.Append(complete);
            return EvidenceAdmission.Receipt(complete, source, current.Requirement, current.Step);
        }, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ImplementationUpdateDetail> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        UpdateAdmission retained = await EvidenceAdmission.ReadUpdateAsync(store, workspaceId, updateId, cancellationToken).ConfigureAwait(false);
        return EvidenceAdmission.MapDetail(retained.Replay!, retained.Source, retained.Requirement, retained.Step);
    }

    /// <inheritdoc />
    public async Task<ImplementationHistory> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        int? beforeSequence, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        HistoryRead history = await EvidenceAdmission.ReadHistoryAsync(store, workspaceId, stepId, requirementId, sourceId, refName, beforeSequence,
            cancellationToken).ConfigureAwait(false);
        return history.Page(history.Source);
    }

    /// <inheritdoc />
    public Task<int> RedactAsync(Guid workspaceId, Guid updateId, int? location, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return store.WriteAsync(workspaceId, async writer =>
        {
            ImplementationUpdate update = await writer.UpdateAsync(workspaceId, updateId, cancellationToken).ConfigureAwait(false)
                ?? throw EvidenceAdmission.UpdateUnavailable();
            return location is < 1 || location > update.Locations.Length
                ? throw new DesignerValidationException(update.Locations.IsEmpty
                    ? "This assessment has no code locations."
                    : $"This assessment has the code locations 1 to {update.Locations.Length}.")
                : await writer.LeaveOutExcerptsAsync(workspaceId, updateId, location - 1, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static CodeLocation[] Complete(RecordImplementationUpdate request, CapturedCode[]? code)
    {
        if (code is null || code.Length != request.Locations.Length)
        {
            throw new DesignerValidationException("Every code location needs the commit that last changed its file.");
        }

        if (code.Sum(item => item.Excerpt is { } text ? (long)Encoding.UTF8.GetByteCount(text) : 0) > MaximumExcerptBytes)
        {
            throw new DesignerValidationException("All excerpts together may hold at most 1 MiB of text.");
        }

        Array.ForEach(code, item => StoredText.RequireExcerpt(item.Excerpt));
        return [.. request.Locations.Zip(code, (location, item) => new CodeLocation(request.GitRepositorySourceId, location.RelativePath,
            location.StartLine, location.EndLine, item.Excerpt, GitSourceInput.Commit(item.LastChangedCommit), location.Explanation,
            location.ArchiveEntryPath))];
    }

    // The step's flow, or a flow above it, is the root flow of the scenario.
    private static async Task<bool> RequireStepOfScenarioAsync(IDesignerTraceReader reader, CompleteImplementationUpdate update,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = update.Update.WorkspaceId;
        Scenario scenario = await DesignerRules.GetScenarioAsync(reader, workspaceId, update.DomainId, update.ScenarioId, cancellationToken)
            .ConfigureAwait(false);
        var visited = new HashSet<Guid>();
        Guid[] next = scenario.ProcessFlowId is { } root ? [root] : [];
        while (next.Length != 0)
        {
            ProcessStep[] steps = await reader.StepsAsync(workspaceId, update.DomainId, next, includeRetired: true, cancellationToken).ConfigureAwait(false);
            if (steps.Any(step => step.Id == update.Update.StepId))
            {
                return true;
            }

            visited.UnionWith(next);
            next = [.. (await reader.ChildFlowsAsync(workspaceId, update.DomainId, next, cancellationToken).ConfigureAwait(false))
                .Select(flow => flow.Id).Where(id => !visited.Contains(id))];
        }

        throw new DesignerNotFoundException("The process step is not in a flow of the scenario.");
    }
}
