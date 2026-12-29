using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Validates, records, and reads pinned implementation evidence.
/// </summary>
public sealed class DesignerEvidence(IDesignerStore<IDesignerEvidenceReader, IDesignerEvidenceWriter> store,
    IWorkspaceCatalogQueryService catalog, HostedSourceAccess sources, IHostedGitSourceReader git, TimeProvider clock, InspectionPreviews previews) : IDesignerEvidence
{
    private const int CaptureStages = GitEvidenceCapture.Stages;
    private readonly GitEvidenceCapture _capture = new(git, clock, previews);

    /// <inheritdoc />
    public Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string actor,
        CancellationToken cancellationToken) => RecordUpdateAsync(request, actor, null, cancellationToken);

    /// <inheritdoc />
    public async Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string actor,
        IProgress<DesignerProgress>? progress, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        Assessment assessment = EvidenceAdmission.AssessmentOf(request.Assessment);
        request = EvidenceAdmission.Admit(request, assessment);
        actor = DesignerRules.Text(actor, "Review author");
        string fingerprint = ImplementationUpdateFingerprint.Of(request, actor);
        UpdateAdmission admitted = await store.ReadAsync(request.WorkspaceId,
            reader => EvidenceAdmission.AdmitUpdateAsync(reader, request, cancellationToken), cancellationToken).ConfigureAwait(false);
        progress?.Report(new(0, CaptureStages, "Checking access to the hosted repository."));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await sources.ResolveAsync(admitted.Source, cancellationToken).ConfigureAwait(false);
        if (admitted.Replay is { } replay)
        {
            return EvidenceAdmission.ReplayReceipt(replay, admitted, fingerprint);
        }

        GitSourceBaseline baseline;
        CodeLocation[] locations;
        try
        {
            (baseline, locations) = await _capture.ReadAsync(admitted.Source, connection, repository, request, progress, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DesignerConflictException)
        {
            // An overlapping request can commit between admission and the failed capture.
            ImplementationUpdate? retained = await store.ReadAsync(request.WorkspaceId,
                reader => reader.UpdateAsync(request.WorkspaceId, request.UpdateId, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (retained is null || retained.Record.Fingerprint != fingerprint)
            {
                throw;
            }

            return EvidenceAdmission.Receipt(retained, admitted.Source, admitted.Requirement, admitted.Step);
        }

        progress?.Report(new(CaptureStages, CaptureStages, "Recording the assessment."));
        (UpdateAdmission saved, ImplementationUpdate outcome) = await DesignerRules.ValidateAsync(() => store.WriteAsync(request.WorkspaceId, async writer =>
        {
            UpdateAdmission current = await EvidenceAdmission.AdmitUpdateAsync(writer, request, cancellationToken).ConfigureAwait(false);
            if (current.Replay is { } retained)
            {
                return (current, retained);
            }

            var record = new AssessmentRecord(request.UpdateId, request.WorkspaceId, request.StepId, request.RequirementId,
                baseline, new(repository.Identity.Organization, repository.Locator, repository.Name), current.Requirement.Description, current.Step.Description, assessment, request.Summary,
                request.Gaps, clock.GetUtcNow(), actor, current.Sequence, fingerprint);
            var update = new ImplementationUpdate(record, [.. locations]);
            update.Validate();
            writer.Append(update);
            return (current, update);
        }, cancellationToken)).ConfigureAwait(false);

        if (saved.Replay is not null)
        {
            if (saved.Source.Id != admitted.Source.Id)
            {
                await sources.ResolveAsync(saved.Source, cancellationToken).ConfigureAwait(false);
            }

            return EvidenceAdmission.ReplayReceipt(outcome, saved, fingerprint);
        }

        return EvidenceAdmission.Receipt(outcome, saved.Source, saved.Requirement, saved.Step);
    }

    /// <inheritdoc />
    public Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, CancellationToken cancellationToken) =>
        InspectCodeAsync(request, null, cancellationToken);

    /// <inheritdoc />
    public async Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, IProgress<DesignerProgress>? progress,
        CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        CodeSelection selection = GitEvidenceCapture.Admit(request);

        GitRepositorySource source = await store.ReadAsync(request.WorkspaceId, reader =>
            DesignerRules.GetSourceAsync(reader, request.WorkspaceId, request.GitRepositorySourceId, cancellationToken), cancellationToken).ConfigureAwait(false);
        progress?.Report(new(0, CaptureStages, "Checking access to the hosted repository."));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await sources.ResolveAsync(source, cancellationToken).ConfigureAwait(false);
        return await _capture.PreviewAsync(source, connection, repository, selection, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ImplementationUpdateDetail> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        try
        {
            UpdateAdmission retained = await EvidenceAdmission.ReadUpdateAsync(store, workspaceId, updateId, cancellationToken).ConfigureAwait(false);
            ResolvedHostedRepository resolved = (await sources.ResolveAsync(retained.Source, cancellationToken).ConfigureAwait(false)).Repository;
            return EvidenceAdmission.MapDetail(retained.Replay!, HostedSourceAccess.Current(retained.Source, resolved), retained.Requirement, retained.Step);
        }
        catch (DesignerNotFoundException)
        {
            throw EvidenceAdmission.UpdateUnavailable();
        }
    }

    /// <inheritdoc />
    public async Task<ImplementationHistory> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId,
        string refName, int? beforeSequence, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        HistoryRead history = await EvidenceAdmission.ReadHistoryAsync(store, workspaceId, stepId, requirementId, sourceId, refName, beforeSequence,
            cancellationToken).ConfigureAwait(false);
        ResolvedHostedRepository resolved = (await sources.ResolveAsync(history.Source, cancellationToken).ConfigureAwait(false)).Repository;
        return history.Page(HostedSourceAccess.Current(history.Source, resolved));
    }
}
