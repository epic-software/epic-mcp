using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Validates, records, and reads pinned implementation evidence.
/// </summary>
public sealed class DesignerEvidence(IDesignerStore<IDesignerSourceReader, IDesignerSourceWriter> store,
    IWorkspaceCatalogQueryService catalog, HostedSourceAccess sources, IHostedGitSourceReader git, TimeProvider clock, InspectionPreviews previews) : IDesignerEvidence
{
    /// <inheritdoc />
    public async Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, CancellationToken cancellationToken)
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

        GitRepositorySource source = store.Read(reader => DesignerRules.GetSource(reader, request.WorkspaceId, request.GitRepositorySourceId), cancellationToken);
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await sources.ResolveAsync(source, cancellationToken).ConfigureAwait(false);
        (GitSourceBaseline baseline, CodeLocation[] locations) = await CaptureGitAsync(source, connection, repository,
            refName, commit, selections, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        Guid previewId = previews.Remember(request.WorkspaceId, baseline, locations);
        return new(previewId, DesignerViews.Map(HostedSourceAccess.Current(source, repository)), DesignerViews.Map(baseline), locations.Select(MapLocation).ToArray());
    }

    private async Task<(GitSourceBaseline Baseline, CodeLocation[] Locations)> CaptureGitAsync(GitRepositorySource source,
        WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName, string expectedCommit,
        CodeLocationInput[] selections, CancellationToken cancellationToken)
    {
        string head = GitSourceInput.Commit(await git.ReadHeadAsync(connection, repository, refName, cancellationToken).ConfigureAwait(false));
        if (head != expectedCommit)
        {
            throw new DesignerConflictException("The hosted ref moved. Inspect its current head before continuing.");
        }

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

    private static CodeLocationDetail MapLocation(CodeLocation value) => new(value.GitRepositorySourceId, value.RelativePath,
        value.StartLine, value.EndLine, value.Excerpt, value.LastChangedCommit, value.Explanation, value.ArchiveEntryPath);
}
