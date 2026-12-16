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
    private const int HistoryPageSize = 25;

    // Checking access, reading the head and reading the files; recording counts as the end of the last one.
    private const int CaptureStages = 3;

    /// <inheritdoc />
    public Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string actor,
        CancellationToken cancellationToken) => RecordUpdateAsync(request, actor, null, cancellationToken);

    /// <inheritdoc />
    public async Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string actor,
        IProgress<DesignerProgress>? progress, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        Assessment assessment = request.Assessment switch
        {
            ImplementationAssessment.Implemented => Assessment.Implemented,
            ImplementationAssessment.Partial => Assessment.Partial,
            ImplementationAssessment.NoImplementationFound => Assessment.NoImplementationFound,
            _ => throw new DesignerValidationException("Choose a valid assessment.")
        };
        request = Admit(request, assessment);
        actor = DesignerRules.Text(actor, "Review author");
        string fingerprint = ImplementationUpdateFingerprint.Of(request, actor);
        UpdateAdmission admitted = await store.ReadAsync(request.WorkspaceId,
            reader => AdmitUpdateAsync(reader, request, cancellationToken), cancellationToken).ConfigureAwait(false);
        progress?.Report(new(0, CaptureStages, "Checking access to the hosted repository."));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await sources.ResolveAsync(admitted.Source, cancellationToken).ConfigureAwait(false);
        if (admitted.Replay is { } replay)
        {
            return ReplayReceipt(replay, admitted, fingerprint);
        }

        GitSourceBaseline baseline;
        CodeLocation[] locations;
        try
        {
            (baseline, locations) = request.PreviewId is { } id
                ? previews.Read(id, request)
                : await CaptureGitAsync(admitted.Source, connection, repository, request.RefName, request.ScannedHeadCommit,
                    request.Locations, progress, cancellationToken).ConfigureAwait(false);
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

            return Receipt(retained, admitted.Source, admitted.Requirement, admitted.Step);
        }

        progress?.Report(new(CaptureStages, CaptureStages, "Recording the assessment."));
        (UpdateAdmission saved, ImplementationUpdate outcome) = await DesignerRules.ValidateAsync(() => store.WriteAsync(request.WorkspaceId, async writer =>
        {
            UpdateAdmission current = await AdmitUpdateAsync(writer, request, cancellationToken).ConfigureAwait(false);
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

            return ReplayReceipt(outcome, saved, fingerprint);
        }

        return Receipt(outcome, saved.Source, saved.Requirement, saved.Step);
    }

    /// <inheritdoc />
    public Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, CancellationToken cancellationToken) =>
        InspectCodeAsync(request, null, cancellationToken);

    /// <inheritdoc />
    public async Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, IProgress<DesignerProgress>? progress,
        CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        string refName = GitSourceInput.Ref(request.RefName);
        string commit = GitSourceInput.Commit(request.ScannedHeadCommit);
        CodeLocationInput[] selections = AdmitLocations(request.Ranges?.Select(range => range is null
            ? throw new DesignerValidationException("A file range is required.")
            : new CodeLocationInput(range.RelativePath, range.StartLine, range.EndLine, "", range.ArchiveEntryPath)).ToArray(), requireExplanation: false);
        if (selections.Length == 0)
        {
            throw new DesignerValidationException("Select at least one file range to inspect.");
        }

        GitRepositorySource source = await store.ReadAsync(request.WorkspaceId, reader =>
            DesignerRules.GetSourceAsync(reader, request.WorkspaceId, request.GitRepositorySourceId, cancellationToken), cancellationToken).ConfigureAwait(false);
        progress?.Report(new(0, CaptureStages, "Checking access to the hosted repository."));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await sources.ResolveAsync(source, cancellationToken).ConfigureAwait(false);
        (GitSourceBaseline baseline, CodeLocation[] locations) = await CaptureGitAsync(source, connection, repository,
            refName, commit, selections, progress, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new(CaptureStages, CaptureStages, "Read the selected ranges."));
        Guid previewId = previews.Remember(request.WorkspaceId, baseline, locations);
        return new(previewId, DesignerViews.Map(HostedSourceAccess.Current(source, repository)), DesignerViews.Map(baseline), locations.Select(MapLocation).ToArray());
    }

    private async Task<(GitSourceBaseline Baseline, CodeLocation[] Locations)> CaptureGitAsync(GitRepositorySource source,
        WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName, string expectedCommit,
        CodeLocationInput[] selections, IProgress<DesignerProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new(1, CaptureStages, "Reading the branch head."));
        string head = GitSourceInput.Commit(await git.ReadHeadAsync(connection, repository, refName, cancellationToken).ConfigureAwait(false));
        if (head != expectedCommit)
        {
            throw new DesignerConflictException("The hosted ref moved. Inspect its current head before continuing.");
        }

        progress?.Report(new(2, CaptureStages, "Reading the selected files."));
        var baseline = new GitSourceBaseline(source.Id, refName, head, clock.GetUtcNow());
        CodeLocation[] locations = selections.Length == 0 ? [] : await git.ReadLocationsAsync(connection, repository,
            baseline, selections, cancellationToken).ConfigureAwait(false);
        if (locations.Length != selections.Length || locations.Where((location, index) =>
                location.GitRepositorySourceId != source.Id || location.RelativePath != selections[index].RelativePath
                || location.StartLine != selections[index].StartLine || location.EndLine != selections[index].EndLine
                || location.Explanation != selections[index].Explanation || location.ArchiveEntryPath != selections[index].ArchiveEntryPath).Any())
        {
            throw new DesignerSourceException("The captured source did not match the reviewed ranges.");
        }

        return (baseline, locations);
    }

    /// <inheritdoc />
    public async Task<ImplementationUpdateDetail> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        try
        {
            UpdateAdmission retained = await store.ReadAsync(workspaceId, async reader =>
                await ReadRetainedAsync(reader, workspaceId, await reader.UpdateAsync(workspaceId, updateId, cancellationToken).ConfigureAwait(false)
                    ?? throw UpdateUnavailable(), cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            ResolvedHostedRepository resolved = (await sources.ResolveAsync(retained.Source, cancellationToken).ConfigureAwait(false)).Repository;
            return MapDetail(retained.Replay!, HostedSourceAccess.Current(retained.Source, resolved), retained.Requirement, retained.Step);
        }
        catch (DesignerNotFoundException)
        {
            throw UpdateUnavailable();
        }
    }

    /// <inheritdoc />
    public async Task<ImplementationHistory> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId,
        string refName, int? beforeSequence, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        refName = GitSourceInput.Ref(refName);
        if (beforeSequence is < 1)
        {
            throw new DesignerValidationException("A history cursor must be a positive sequence.");
        }

        (GitRepositorySource source, ProcessStep step, Requirement requirement, AssessmentRecord[] updates) = await store.ReadAsync(workspaceId, async reader =>
        {
            if (await reader.LinkAsync(workspaceId, stepId, id, cancellationToken).ConfigureAwait(false) is null)
            {
                throw new DesignerNotFoundException("The step requirement is unavailable.");
            }

            GitRepositorySource retainedSource = await DesignerRules.GetSourceAsync(reader, workspaceId, sourceId, cancellationToken).ConfigureAwait(false);
            ProcessStep retainedStep = await DesignerRules.GetStepAsync(reader, workspaceId, stepId, cancellationToken).ConfigureAwait(false);
            Requirement retainedRequirement = await DesignerRules.GetRequirementAsync(reader, workspaceId, id, cancellationToken).ConfigureAwait(false);
            return (retainedSource, retainedStep, retainedRequirement, await reader.HistoryAsync(workspaceId, stepId, id, sourceId, refName,
                beforeSequence, HistoryPageSize + 1, cancellationToken).ConfigureAwait(false));
        }, cancellationToken).ConfigureAwait(false);
        ResolvedHostedRepository resolved = (await sources.ResolveAsync(source, cancellationToken).ConfigureAwait(false)).Repository;
        ImplementationUpdateSummary[] page = updates.Take(HistoryPageSize)
            .Select(update => DesignerViews.Summarize(update, HostedSourceAccess.Current(source, resolved), requirement, step)).ToArray();
        return new(page, updates.Length > HistoryPageSize ? page[^1].Sequence : null);
    }

    private static DesignerNotFoundException UpdateUnavailable() => new("The implementation update is unavailable.");

    private static async Task<UpdateAdmission> ReadRetainedAsync(IDesignerEvidenceReader reader, Guid workspaceId, ImplementationUpdate existing,
        CancellationToken cancellationToken)
    {
        GitRepositorySource source = await DesignerRules.GetSourceAsync(reader, workspaceId, existing.Record.Baseline.GitRepositorySourceId,
            cancellationToken).ConfigureAwait(false);
        ProcessStep step = await DesignerRules.GetStepAsync(reader, workspaceId, existing.Record.StepId, cancellationToken).ConfigureAwait(false);
        Requirement requirement = await DesignerRules.GetRequirementAsync(reader, workspaceId, existing.Record.RequirementId, cancellationToken)
            .ConfigureAwait(false);
        return new(source, step, requirement, existing.Record.Sequence, existing);
    }

    private static async Task<UpdateAdmission> AdmitUpdateAsync(IDesignerEvidenceReader reader, RecordImplementationUpdate request,
        CancellationToken cancellationToken)
    {
        if (await reader.UpdateAsync(request.WorkspaceId, request.UpdateId, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return await ReadRetainedAsync(reader, request.WorkspaceId, existing, cancellationToken).ConfigureAwait(false);
        }

        GitRepositorySource source = await DesignerRules.GetSourceAsync(reader, request.WorkspaceId, request.GitRepositorySourceId, cancellationToken)
            .ConfigureAwait(false);
        ProcessStep step = await DesignerRules.GetStepAsync(reader, request.WorkspaceId, request.StepId, cancellationToken).ConfigureAwait(false);
        Requirement requirement = await DesignerRules.GetRequirementAsync(reader, request.WorkspaceId, request.RequirementId, cancellationToken)
            .ConfigureAwait(false);
        DesignerRules.RequireActive(step);
        if (await reader.LinkAsync(request.WorkspaceId, request.StepId, request.RequirementId, cancellationToken).ConfigureAwait(false)
            is not { UnlinkedAtUtc: null })
        {
            throw new DesignerConflictException("An implementation update needs an active step requirement.");
        }

        DesignerRules.RequireWording(request.ExpectedRequirementVersion, requirement.Description);
        DesignerRules.RequireWording(request.ExpectedStepVersion, step.Description);
        AssessmentRecord? latest = (await reader.HistoryAsync(request.WorkspaceId, request.StepId, request.RequirementId,
            source.Id, request.RefName, null, 1, cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        if (latest?.Id != request.ExpectedLatestUpdateId)
        {
            throw new DesignerConflictException("The latest implementation update changed. Reload it before continuing.");
        }

        return new(source, step, requirement, checked((latest?.Sequence ?? 0) + 1), null);
    }

    private static RecordImplementationUpdate Admit(RecordImplementationUpdate request, Assessment assessment)
    {
        DesignerRules.RequireId(request.UpdateId, "Update ID");
        CodeLocationInput[] locations = AdmitLocations(request.Locations);
        if (!ImplementationUpdate.MatchesEvidence(assessment, locations.Length != 0, request.Gaps))
        {
            throw new DesignerValidationException("Choose an assessment with matching evidence, distinct code ranges and any applicable gaps.");
        }

        return request with
        {
            RequirementId = DesignerRules.Validate(() => Requirement.NormalizeId(request.RequirementId)),
            RefName = GitSourceInput.Ref(request.RefName),
            ScannedHeadCommit = GitSourceInput.Commit(request.ScannedHeadCommit),
            ExpectedRequirementVersion = DesignerRules.Text(request.ExpectedRequirementVersion, "Requirement wording version").ToLowerInvariant(),
            ExpectedStepVersion = DesignerRules.Text(request.ExpectedStepVersion, "Step wording version").ToLowerInvariant(),
            Summary = DesignerRules.Text(request.Summary, "Implementation summary"),
            Gaps = string.IsNullOrWhiteSpace(request.Gaps) ? null : request.Gaps.Trim(),
            Locations = locations
        };
    }

    private static CodeLocationInput[] AdmitLocations(CodeLocationInput[]? values, bool requireExplanation = true)
    {
        if (values is { Length: > 50 })
        {
            throw new DesignerValidationException("Select at most 50 file ranges per inspection.");
        }

        CodeLocationInput[] locations = (values ?? []).Select(location => GitSourceInput.Location(location, requireExplanation)).ToArray();
        return locations.DistinctBy(location => (location.RelativePath, location.ArchiveEntryPath, location.StartLine, location.EndLine)).Count() == locations.Length
            ? locations : throw new DesignerValidationException("Select distinct file ranges.");
    }

    private static ImplementationUpdateDetail MapDetail(ImplementationUpdate value, GitRepositorySource source, Requirement requirement,
        ProcessStep step) => new(DesignerViews.Summarize(value.Record, source, requirement, step), value.Record.ReviewedRequirementDescription,
        value.Record.ReviewedStepDescription, value.Locations.Select(MapLocation).ToArray());

    private static ImplementationUpdateDetail ReplayReceipt(ImplementationUpdate replay, UpdateAdmission admitted, string fingerprint) =>
        replay.Record.Fingerprint == fingerprint
            ? Receipt(replay, admitted.Source, admitted.Requirement, admitted.Step)
            : throw new DesignerConflictException("The implementation update ID already has a different request.");

    private static ImplementationUpdateDetail Receipt(ImplementationUpdate value, GitRepositorySource source, Requirement requirement,
        ProcessStep step)
    {
        GitSourceLabels labels = value.Record.SourceLabels;
        ImplementationUpdateDetail detail = MapDetail(value, source with
        {
            ProviderOrganization = labels.Organization,
            RepositoryLocator = labels.Locator,
            RepositoryName = labels.RepositoryName
        }, requirement, step);
        return detail with { Update = detail.Update with { EarlierRequirementWording = false, EarlierStepWording = false } };
    }

    private static CodeLocationDetail MapLocation(CodeLocation value) => new(value.GitRepositorySourceId, value.RelativePath,
        value.StartLine, value.EndLine, value.Excerpt, value.LastChangedCommit, value.Explanation, value.ArchiveEntryPath);

    private sealed record UpdateAdmission(GitRepositorySource Source, ProcessStep Step, Requirement Requirement, int Sequence,
        ImplementationUpdate? Replay);
}
