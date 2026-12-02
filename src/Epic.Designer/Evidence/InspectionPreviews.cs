using Epic.Designer.Contracts;
using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Holds a short-lived, bounded inspection between preview and recording.
/// </summary>
public sealed class InspectionPreviews(TimeProvider clock)
{
    private const int Capacity = 16;
    private static readonly TimeSpan s_lifetime = TimeSpan.FromMinutes(10);
    private readonly Dictionary<Guid, Entry> _entries = [];
    private readonly object _gate = new();

    /// <summary>
    /// Reserves a preview ID for the already verified snapshot.
    /// </summary>
    internal Guid Remember(Guid workspaceId, GitSourceBaseline baseline, CodeLocation[] locations)
    {
        lock (_gate)
        {
            if (_entries.Count == Capacity)
            {
                _entries.Remove(_entries.MinBy(item => item.Value.Expires).Key);
            }

            var id = Guid.NewGuid();
            _entries.Add(id, new(workspaceId, baseline, locations, clock.GetUtcNow() + s_lifetime));
            return id;
        }
    }

    /// <summary>
    /// Requires the same baseline for reuse and the same ranges when recording code locations.
    /// </summary>
    internal (GitSourceBaseline Baseline, CodeLocation[] Locations) Read(Guid id, RecordImplementationUpdate request)
    {
        Entry? entry;
        lock (_gate)
        {
            _entries.TryGetValue(id, out entry);
        }

        if (entry is null || entry.Expires <= clock.GetUtcNow() || entry.WorkspaceId != request.WorkspaceId
            || entry.Baseline.GitRepositorySourceId != request.GitRepositorySourceId || entry.Baseline.RefName != request.RefName
            || entry.Baseline.ScannedHeadCommit != request.ScannedHeadCommit)
        {
            throw new DesignerConflictException("The preview is unavailable for this inspection. Preview the selected ranges again.");
        }

        if (request.Assessment == ImplementationAssessment.NoImplementationFound)
        {
            return (entry.Baseline, []);
        }

        if (entry.Locations.Length != request.Locations.Length)
        {
            throw new DesignerConflictException("The selected ranges changed. Preview them again before recording.");
        }

        var locations = new CodeLocation[entry.Locations.Length];
        for (int index = 0; index < locations.Length; index++)
        {
            CodeLocation captured = entry.Locations[index];
            CodeLocationInput requested = request.Locations[index];
            if (captured.RelativePath != requested.RelativePath || captured.ArchiveEntryPath != requested.ArchiveEntryPath
                || captured.StartLine != requested.StartLine || captured.EndLine != requested.EndLine)
            {
                throw new DesignerConflictException("The selected ranges changed. Preview them again before recording.");
            }

            locations[index] = captured with { Explanation = requested.Explanation };
        }

        return (entry.Baseline, locations);
    }

    private sealed record Entry(Guid WorkspaceId, GitSourceBaseline Baseline, CodeLocation[] Locations, DateTimeOffset Expires);
}
