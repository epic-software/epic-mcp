using Epic.Designer.Contracts;
using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Holds the rules of an assessment that do not depend on a provider, for the service that reads the provider itself
/// and for the one that stores what a PC read.
/// </summary>
internal static class EvidenceAdmission
{
    private const int HistoryPageSize = 25;

    /// <summary>
    /// Reports an update that does not exist, or that the caller may not see.
    /// </summary>
    internal static DesignerNotFoundException UpdateUnavailable() => new("The implementation update is unavailable.");

    /// <summary>
    /// Maps the assessment of a request to the model.
    /// </summary>
    internal static Assessment AssessmentOf(ImplementationAssessment value) => value switch
    {
        ImplementationAssessment.Implemented => Assessment.Implemented,
        ImplementationAssessment.Partial => Assessment.Partial,
        ImplementationAssessment.NoImplementationFound => Assessment.NoImplementationFound,
        _ => throw new DesignerValidationException("Choose a valid assessment.")
    };

    /// <summary>
    /// Reads one retained update with what it belongs to.
    /// </summary>
    internal static Task<UpdateAdmission> ReadUpdateAsync(IDesignerReadStore<IDesignerEvidenceReader> store, Guid workspaceId, Guid updateId,
        CancellationToken cancellationToken) =>
        store.ReadAsync(workspaceId, async reader =>
            await ReadRetainedAsync(reader, workspaceId, await reader.UpdateAsync(workspaceId, updateId, cancellationToken).ConfigureAwait(false)
                ?? throw UpdateUnavailable(), cancellationToken).ConfigureAwait(false), cancellationToken);

    /// <summary>
    /// Reads one page of assessments, and one more to know whether an older page exists.
    /// </summary>
    internal static async Task<HistoryRead> ReadHistoryAsync(IDesignerReadStore<IDesignerEvidenceReader> store, Guid workspaceId, Guid stepId,
        string requirementId, Guid sourceId, string refName, int? beforeSequence, CancellationToken cancellationToken)
    {
        string id = DesignerRules.Validate(() => Requirement.NormalizeId(requirementId));
        refName = GitSourceInput.Ref(refName);
        if (beforeSequence is < 1)
        {
            throw new DesignerValidationException("A history cursor must be a positive sequence.");
        }

        return await store.ReadAsync(workspaceId, async reader =>
        {
            if (await reader.LinkAsync(workspaceId, stepId, id, cancellationToken).ConfigureAwait(false) is null)
            {
                throw new DesignerNotFoundException("The step requirement is unavailable.");
            }

            GitRepositorySource source = await DesignerRules.GetSourceAsync(reader, workspaceId, sourceId, cancellationToken).ConfigureAwait(false);
            ProcessStep step = await DesignerRules.GetStepAsync(reader, workspaceId, stepId, cancellationToken).ConfigureAwait(false);
            Requirement requirement = await DesignerRules.GetRequirementAsync(reader, workspaceId, id, cancellationToken).ConfigureAwait(false);
            return new HistoryRead(source, step, requirement, await reader.HistoryAsync(workspaceId, stepId, id, sourceId, refName,
                beforeSequence, HistoryPageSize + 1, cancellationToken).ConfigureAwait(false), HistoryPageSize);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Completes a retained update with the source, the step and the requirement it belongs to.
    /// </summary>
    internal static async Task<UpdateAdmission> ReadRetainedAsync(IDesignerEvidenceReader reader, Guid workspaceId, ImplementationUpdate existing,
        CancellationToken cancellationToken)
    {
        GitRepositorySource source = await DesignerRules.GetSourceAsync(reader, workspaceId, existing.Record.Baseline.GitRepositorySourceId,
            cancellationToken).ConfigureAwait(false);
        ProcessStep step = await DesignerRules.GetStepAsync(reader, workspaceId, existing.Record.StepId, cancellationToken).ConfigureAwait(false);
        Requirement requirement = await DesignerRules.GetRequirementAsync(reader, workspaceId, existing.Record.RequirementId, cancellationToken)
            .ConfigureAwait(false);
        return new(source, step, requirement, existing.Record.Sequence, existing);
    }

    /// <summary>
    /// Checks a new assessment against the current model, or finds the update that its ID already names.
    /// </summary>
    internal static async Task<UpdateAdmission> AdmitUpdateAsync(IDesignerEvidenceReader reader, RecordImplementationUpdate request,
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

    /// <summary>
    /// Normalizes the request and refuses one whose members do not belong together.
    /// </summary>
    internal static RecordImplementationUpdate Admit(RecordImplementationUpdate request, Assessment assessment)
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

    /// <summary>
    /// Bounds the selection and requires distinct ranges.
    /// </summary>
    internal static CodeLocationInput[] AdmitLocations(CodeLocationInput[]? values, bool requireExplanation = true)
    {
        if (values is { Length: > 50 })
        {
            throw new DesignerValidationException("Select at most 50 file ranges per inspection.");
        }

        CodeLocationInput[] locations = (values ?? []).Select(location => GitSourceInput.Location(location, requireExplanation)).ToArray();
        return locations.DistinctBy(location => (location.RelativePath, location.ArchiveEntryPath, location.StartLine, location.EndLine)).Count() == locations.Length
            ? locations : throw new DesignerValidationException("Select distinct file ranges.");
    }

    /// <summary>
    /// Maps an update with its locations to the detail contract.
    /// </summary>
    internal static ImplementationUpdateDetail MapDetail(ImplementationUpdate value, GitRepositorySource source, Requirement requirement,
        ProcessStep step) => new(DesignerViews.Summarize(value.Record, source, requirement, step), value.Record.ReviewedRequirementDescription,
        value.Record.ReviewedStepDescription, value.Locations.Select(MapLocation).ToArray());

    /// <summary>
    /// Answers a repeat with the receipt of the update, and refuses other content under the same ID.
    /// </summary>
    internal static ImplementationUpdateDetail ReplayReceipt(ImplementationUpdate replay, UpdateAdmission admitted, string fingerprint) =>
        replay.Record.Fingerprint == fingerprint
            ? Receipt(replay, admitted.Source, admitted.Requirement, admitted.Step)
            : throw new DesignerConflictException("The implementation update ID already has a different request.", DesignerConflictReason.KeyReused);

    /// <summary>
    /// Maps an update as it was when it was recorded, with the labels its source had then.
    /// </summary>
    internal static ImplementationUpdateDetail Receipt(ImplementationUpdate value, GitRepositorySource source, Requirement requirement,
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

    /// <summary>
    /// Maps a code location to its detail contract.
    /// </summary>
    internal static CodeLocationDetail MapLocation(CodeLocation value) => new(value.GitRepositorySourceId, value.RelativePath,
        value.StartLine, value.EndLine, value.Excerpt, value.LastChangedCommit, value.Explanation, value.ArchiveEntryPath);
}

/// <summary>
/// Pairs what an assessment belongs to with its place in the sequence, or with the update that its ID already names.
/// </summary>
internal sealed record UpdateAdmission(GitRepositorySource Source, ProcessStep Step, Requirement Requirement, int Sequence,
    ImplementationUpdate? Replay);

/// <summary>
/// Carries the assessments of a page, newest first, with one more when an older page exists.
/// </summary>
internal sealed record HistoryRead(GitRepositorySource Source, ProcessStep Step, Requirement Requirement, AssessmentRecord[] Updates, int PageSize)
{
    /// <summary>
    /// Maps the page with the source as the caller may see it.
    /// </summary>
    internal ImplementationHistory Page(GitRepositorySource source)
    {
        ImplementationUpdateSummary[] page = [.. Updates.Take(PageSize).Select(update => DesignerViews.Summarize(update, source, Requirement, Step))];
        return new(page, Updates.Length > PageSize ? page[^1].Sequence : null);
    }
}
