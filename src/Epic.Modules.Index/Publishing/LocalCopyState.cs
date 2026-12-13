using System.Text.Json.Serialization;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Names how one thing stands on this PC against the host, as the Epic view reads it. The wire names are lower camel case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<LocalCopyState>))]
internal enum LocalCopyState
{
    /// <summary>
    /// This PC holds it and the host does not.
    /// </summary>
    [JsonStringEnumMemberName("onlyLocal")]
    OnlyLocal,

    /// <summary>
    /// The host holds it and this PC does not.
    /// </summary>
    [JsonStringEnumMemberName("onlyOnHost")]
    OnlyOnHost,

    /// <summary>
    /// Both hold the same.
    /// </summary>
    [JsonStringEnumMemberName("same")]
    Same,

    /// <summary>
    /// A dossier with a newer revision on this PC.
    /// </summary>
    [JsonStringEnumMemberName("localAhead")]
    LocalAhead,

    /// <summary>
    /// A dossier with a newer revision on the host.
    /// </summary>
    [JsonStringEnumMemberName("hostAhead")]
    HostAhead,

    /// <summary>
    /// A dossier that changed in both places. The person chooses.
    /// </summary>
    [JsonStringEnumMemberName("changedInBoth")]
    ChangedInBoth,

    /// <summary>
    /// Two documents that cannot be told apart or brought together. Neither a fetch nor a publish touches it.
    /// </summary>
    [JsonStringEnumMemberName("clash")]
    Clash
}
