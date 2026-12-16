using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Names where the Designer models of a call are kept.
/// </summary>
/// <remarks>
/// The two storages hold separate models. Nothing copies a model from one to the other, and a workspace with the same
/// ID can have models in both. A PC that is connected to a host registers the services of the host under
/// <see cref="Connected"/>; the services without a key are those of the database on the PC. The wire names are lower case.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<DesignerStorage>))]
public enum DesignerStorage
{
    /// <summary>
    /// The host that the installation is connected to. The people who sign in to that host share its models.
    /// </summary>
    [JsonStringEnumMemberName("connected")]
    Connected,

    /// <summary>
    /// The database on this PC. Its models are the person's own and are on no host.
    /// </summary>
    [JsonStringEnumMemberName("local")]
    Local
}
