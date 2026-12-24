using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Reads selected code at the head of a hosted branch, for an assessment that this PC stores and for one that it sends
/// to a host.
/// </summary>
/// <param name="git">The hosted Git reader.</param>
/// <param name="clock">The clock that dates a scan.</param>
/// <param name="previews">The inspections that a recording can reuse.</param>
internal sealed class GitEvidenceCapture(IHostedGitSourceReader git, TimeProvider clock, InspectionPreviews previews)
{
    /// <summary>
    /// The stages of a capture: checking access, reading the head and reading the files. Recording counts as the end of
    /// the last one.
    /// </summary>
    internal const int Stages = 3;

    /// <summary>
    /// Admits the ranges of an inspection before anything is read.
    /// </summary>
    internal static CodeSelection Admit(InspectGitCode request)
    {
        string refName = GitSourceInput.Ref(request.RefName);
        string commit = GitSourceInput.Commit(request.ScannedHeadCommit);
        CodeLocationInput[] ranges = EvidenceAdmission.AdmitLocations(request.Ranges?.Select(range => range is null
            ? throw new DesignerValidationException("A file range is required.")
            : new CodeLocationInput(range.RelativePath, range.StartLine, range.EndLine, "", range.ArchiveEntryPath)).ToArray(), requireExplanation: false);
        return ranges.Length == 0
            ? throw new DesignerValidationException("Select at least one file range to inspect.")
            : new(refName, commit, ranges);
    }

    /// <summary>
    /// Takes the evidence of an admitted assessment from its preview, or reads it now.
    /// </summary>
    internal async Task<(GitSourceBaseline Baseline, CodeLocation[] Locations)> ReadAsync(GitRepositorySource source,
        WorkspaceProviderConnection connection, ResolvedHostedRepository repository, RecordImplementationUpdate request,
        IProgress<DesignerProgress>? progress, CancellationToken cancellationToken) =>
        request.PreviewId is { } id
            ? previews.Read(id, request)
            : await CaptureAsync(source, connection, repository, request.RefName, request.ScannedHeadCommit, request.Locations, progress,
                cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Reads a selection and keeps it for a recording that follows.
    /// </summary>
    internal async Task<GitInspectionEvidence> PreviewAsync(GitRepositorySource source, WorkspaceProviderConnection connection,
        ResolvedHostedRepository repository, CodeSelection selection, IProgress<DesignerProgress>? progress, CancellationToken cancellationToken)
    {
        (GitSourceBaseline baseline, CodeLocation[] locations) = await CaptureAsync(source, connection, repository,
            selection.RefName, selection.Commit, selection.Ranges, progress, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new(Stages, Stages, "Read the selected ranges."));
        Guid previewId = previews.Remember(source.WorkspaceId, baseline, locations);
        return new(previewId, DesignerViews.Map(HostedSourceAccess.Current(source, repository)), DesignerViews.Map(baseline),
            locations.Select(EvidenceAdmission.MapLocation).ToArray());
    }

    private async Task<(GitSourceBaseline Baseline, CodeLocation[] Locations)> CaptureAsync(GitRepositorySource source,
        WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName, string expectedCommit,
        CodeLocationInput[] selections, IProgress<DesignerProgress>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new(1, Stages, "Reading the branch head."));
        string head = GitSourceInput.Commit(await git.ReadHeadAsync(connection, repository, refName, cancellationToken).ConfigureAwait(false));
        if (head != expectedCommit)
        {
            throw new DesignerConflictException("The hosted ref moved. Inspect its current head before continuing.");
        }

        progress?.Report(new(2, Stages, "Reading the selected files."));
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
}

/// <summary>
/// Carries the admitted ranges of one inspection.
/// </summary>
internal sealed record CodeSelection(string RefName, string Commit, CodeLocationInput[] Ranges);
