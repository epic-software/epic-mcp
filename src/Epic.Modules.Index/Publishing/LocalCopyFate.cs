using System.Text.Json.Serialization;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Names what a fetch or a publish did with one thing, as the Epic view reads it. The wire names are lower camel case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<LocalCopyFate>))]
internal enum LocalCopyFate
{
    /// <summary>
    /// The run stored it in the place it was going to. In a comparison: a publish would send it.
    /// </summary>
    [JsonStringEnumMemberName("done")]
    Done,

    /// <summary>
    /// The place it was going to already held it.
    /// </summary>
    [JsonStringEnumMemberName("alreadyThere")]
    AlreadyThere,

    /// <summary>
    /// It was left as it is. The step says why.
    /// </summary>
    [JsonStringEnumMemberName("left")]
    Left
}
