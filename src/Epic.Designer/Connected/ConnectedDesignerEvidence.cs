using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Records evidence on the host a PC is connected to. The PC checks access and reads the code with its own
/// credentials; the host gets the complete assessment and no credential.
/// </summary>
/// <param name="host">The evidence of the host.</param>
/// <param name="hostSources">The Git sources of the host.</param>
/// <param name="connections">The provider connections of the workspace on this PC.</param>
/// <param name="access">Checks access at the provider with the credentials of this PC.</param>
/// <param name="git">The hosted Git reader.</param>
/// <param name="clock">The clock that dates a scan.</param>
/// <param name="previews">The inspections that a recording can reuse.</param>
/// <param name="sourceText">Whether the person lets this PC send source text to this host.</param>
public sealed class ConnectedDesignerEvidence(IDesignerEvidenceRecords host, IDesignerSourceRecords hostSources,
    IWorkspaceProviderConnections connections, HostedSourceAccess access, IHostedGitSourceReader git, TimeProvider clock,
    InspectionPreviews previews, HostSourceText sourceText) : IDesignerConnectedEvidence
{
    private const int Stages = GitEvidenceCapture.Stages;
    private readonly GitEvidenceCapture _capture = new(git, clock, previews);
    private readonly HostSourceAccess _sources = new(connections, access);

    /// <inheritdoc />
    public async Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string domainId, string scenarioId,
        bool includeSource, IProgress<DesignerProgress>? progress, CancellationToken cancellationToken)
    {
        if (includeSource && !sourceText.Allowed)
        {
            throw new DesignerValidationException("This PC does not send source text to the host, so nothing was read or recorded. Leave includeSource " +
                "out to record the paths, line ranges and explanations without the text. Only the person can allow it, outside this conversation. " +
                sourceText.Instruction);
        }

        request = RecordedText.Admit(EvidenceAdmission.Admit(request, EvidenceAdmission.AssessmentOf(request.Assessment)));
        // A second capture has another scan time, which would make it another request under the same ID. So the host is
        // asked first whether the assessment is there.
        if (await FindAsync(request, includeSource, cancellationToken).ConfigureAwait(false) is { } earlier)
        {
            return earlier;
        }

        GitSourceDetail recorded = (await hostSources.ReadAsync(request.WorkspaceId, request.GitRepositorySourceId, null, cancellationToken)
            .ConfigureAwait(false)).Source;
        progress?.Report(new(0, Stages, "Checking access to the hosted repository."));
        (GitRepositorySource source, WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await _sources.OpenAsync(recorded, cancellationToken).ConfigureAwait(false);
        try
        {
            (GitSourceBaseline baseline, CodeLocation[] locations) = await _capture.ReadAsync(source, connection, repository, request, progress,
                cancellationToken).ConfigureAwait(false);
            if (includeSource)
            {
                Array.ForEach(locations, location => StoredText.RequireExcerpt(location.Excerpt));
            }

            progress?.Report(new(Stages, Stages, "Recording the assessment on the host."));
            return await host.RecordAsync(new(domainId, scenarioId, request with { PreviewId = null }, baseline.ScannedAtUtc,
                [.. locations.Select(location => new CapturedCode(location.LastChangedCommit, includeSource ? location.Excerpt : null))]),
                author: null, cancellationToken).ConfigureAwait(false);
        }
        catch (DesignerConflictException)
        {
            // An overlapping send of the same assessment can be recorded in the meantime.
            if (await FindAsync(request, includeSource, cancellationToken).ConfigureAwait(false) is { } overlapping)
            {
                return overlapping;
            }

            throw;
        }
    }

    /// <inheritdoc />
    /// <remarks>Not offered: the host needs the scenario, and takes the author from the sign-in.</remarks>
    public Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string actor, CancellationToken cancellationToken) =>
        RecordUpdateAsync(request, actor, null, cancellationToken);

    /// <inheritdoc />
    /// <remarks>Not offered: the host needs the scenario, and takes the author from the sign-in.</remarks>
    public Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string actor,
        IProgress<DesignerProgress>? progress, CancellationToken cancellationToken) =>
        Task.FromException<ImplementationUpdateDetail>(new DesignerValidationException("Name the scenario of the step to record evidence on the host."));

    /// <inheritdoc />
    public Task<ImplementationUpdateDetail> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken) =>
        host.ReadUpdateAsync(workspaceId, updateId, cancellationToken);

    /// <inheritdoc />
    public Task<ImplementationHistory> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        int? beforeSequence, CancellationToken cancellationToken) =>
        host.ReadHistoryAsync(workspaceId, stepId, requirementId, sourceId, refName, beforeSequence, cancellationToken);

    /// <inheritdoc />
    public Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, CancellationToken cancellationToken) =>
        InspectCodeAsync(request, null, cancellationToken);

    /// <inheritdoc />
    /// <remarks>The text of the lines is read at the provider and stays on this PC.</remarks>
    public async Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, IProgress<DesignerProgress>? progress,
        CancellationToken cancellationToken)
    {
        CodeSelection selection = GitEvidenceCapture.Admit(request);
        GitSourceDetail recorded = (await hostSources.ReadAsync(request.WorkspaceId, request.GitRepositorySourceId, null, cancellationToken)
            .ConfigureAwait(false)).Source;
        progress?.Report(new(0, Stages, "Checking access to the hosted repository."));
        (GitRepositorySource source, WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await _sources.OpenAsync(recorded, cancellationToken).ConfigureAwait(false);
        return await _capture.PreviewAsync(source, connection, repository, selection, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ImplementationUpdateDetail?> FindAsync(RecordImplementationUpdate request, bool includeSource, CancellationToken cancellationToken)
    {
        ImplementationUpdateDetail found;
        try
        {
            found = await host.ReadUpdateAsync(request.WorkspaceId, request.UpdateId, cancellationToken).ConfigureAwait(false);
        }
        catch (DesignerNotFoundException)
        {
            return null;
        }

        return Same(found, request, includeSource)
            ? found
            : throw new DesignerConflictException("The implementation update ID already has a different request.", DesignerConflictReason.KeyReused);
    }

    // The wording versions are those of the wording that the host retained. Two things of a request are not compared, because
    // the record does not show them: the latest update that the caller expected, and who sent it. The answer names its author.
    private static bool Same(ImplementationUpdateDetail found, RecordImplementationUpdate request, bool includeSource)
    {
        ImplementationUpdateSummary update = found.Update;
        return (update.StepId, update.RequirementId, update.Source.Id, update.Baseline.RefName, update.Baseline.ScannedHeadCommit, update.Assessment,
                update.Summary, update.Gaps)
            == (request.StepId, request.RequirementId, request.GitRepositorySourceId, request.RefName, request.ScannedHeadCommit, request.Assessment,
                request.Summary, request.Gaps)
            && Requirement.MatchesVersion(found.ReviewedRequirementDescription, request.ExpectedRequirementVersion)
            && Requirement.MatchesVersion(found.ReviewedStepDescription, request.ExpectedStepVersion)
            && found.Locations.Select(item => (new CodeLocationInput(item.RelativePath, item.StartLine, item.EndLine, item.Explanation,
                    item.ArchiveEntryPath), item.Excerpt is not null))
                .SequenceEqual(request.Locations.Select(item => (item, includeSource)));
    }
}
