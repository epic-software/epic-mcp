using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Shows every source with the labels of its last registration. No provider is asked, so none can be unavailable.
/// </summary>
public sealed class RecordedSources : ISourceVisibility
{
    /// <inheritdoc />
    public Task<VisibleSources> VisibleAsync(IEnumerable<GitRepositorySource> sources, CancellationToken cancellationToken) =>
        Task.FromResult(new VisibleSources(sources.DistinctBy(source => source.Id).ToDictionary(source => source.Id), false));
}
