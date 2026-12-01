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

    private sealed record Entry(Guid WorkspaceId, GitSourceBaseline Baseline, CodeLocation[] Locations, DateTimeOffset Expires);
}
