using System.Text.Json.Serialization;

namespace Epic.Index;

/// <summary>
/// Names where the Index data of a call is kept.
/// </summary>
/// <remarks>
/// The two storages hold separate data. Nothing copies an index from one to the other, and an index of the same
/// workspace and key can exist in both. The wire names are lower case.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<IndexStorage>))]
public enum IndexStorage
{
    /// <summary>
    /// The host that the installation is connected to. The people who sign in to that host share its indexes.
    /// </summary>
    [JsonStringEnumMemberName("connected")]
    Connected,

    /// <summary>
    /// The database on this PC. Its indexes are the person's own and are on no host.
    /// </summary>
    [JsonStringEnumMemberName("local")]
    Local
}
