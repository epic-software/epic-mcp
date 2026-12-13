using System.Text.Json.Serialization;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Names the kind of a thing as the Epic view reads it. The wire names are lower camel case.
/// </summary>
/// <remarks>
/// The view reads these names, so they are spelled here and do not follow a member of the pairing that gets another name.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<LocalCopyKind>))]
internal enum LocalCopyKind
{
    /// <summary>
    /// The index itself.
    /// </summary>
    [JsonStringEnumMemberName("index")]
    Index,

    /// <summary>
    /// A folder.
    /// </summary>
    [JsonStringEnumMemberName("folder")]
    Folder,

    /// <summary>
    /// A document.
    /// </summary>
    [JsonStringEnumMemberName("document")]
    Document,

    /// <summary>
    /// A dossier.
    /// </summary>
    [JsonStringEnumMemberName("dossier")]
    Dossier
}
