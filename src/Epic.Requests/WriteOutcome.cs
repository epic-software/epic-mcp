using System.Text.Json.Serialization;

namespace Epic.Mcp;

/// <summary>
/// States what a failed tool call settled about the write it was asked to make.
/// </summary>
/// <remarks>
/// An app decides from this value whether a write may be sent again or must first be reconciled. An error
/// result without a stated outcome settles nothing, and a caller must treat the write as possibly committed.
/// The member names are the wire values.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<WriteOutcome>))]
public enum WriteOutcome
{
    /// <summary>
    /// This attempt was refused before it could commit. It says nothing about an earlier send of the same write.
    /// </summary>
    Rejected,

    /// <summary>
    /// The write did not commit, including any earlier send of it, so the caller may release the intent.
    /// </summary>
    NotCommitted,

    /// <summary>
    /// The write may or may not have committed. The caller must reconcile with the same operation key.
    /// </summary>
    Unknown
}
