using System.Text.Json;
using Epic.Requests;

namespace Epic.Modules.Designer.Api.Wire;

/// <summary>
/// The body of <c>POST /api/designer/v1/requests</c>: the six members of a typed request, as the tool
/// <c>designer_change</c> takes them, and the door the request came through on the PC.
/// </summary>
/// <param name="Type">Name of the request type, such as <c>designer.save_domain</c>.</param>
/// <param name="Version">Version of the contract that the caller read.</param>
/// <param name="RequestId">ID of this request. The same ID with the same content is a repeat.</param>
/// <param name="Target">Address of what the request acts on.</param>
/// <param name="Input">The fields of the request type.</param>
/// <param name="Door">The door the request came through on the PC: <c>model_tool</c>, <c>view_tool</c> or <c>http</c>.</param>
/// <param name="Preconditions">What must hold, such as <c>expectedVersion</c>, as strings; absent or <see langword="null"/> for none.</param>
internal sealed record DesignerRequestBody(string Type, int Version, Guid RequestId, string Target, JsonElement Input, string Door,
    JsonElement? Preconditions = null)
{
    /// <summary>
    /// Gets the envelope that the pipeline takes.
    /// </summary>
    /// <returns>The envelope.</returns>
    internal RequestEnvelope Envelope() => new(Type, Version, RequestId, Target, Preconditions, Input);

    /// <summary>
    /// Reads the door by its name.
    /// </summary>
    /// <param name="door">The door, when the name is one of a door.</param>
    /// <returns>True when the name is one of a door.</returns>
    internal bool TryReadDoor(out RequestDoor door)
    {
        foreach (RequestDoor known in Enum.GetValues<RequestDoor>())
        {
            if (string.Equals(known.Name(), Door, StringComparison.Ordinal))
            {
                door = known;
                return true;
            }
        }

        door = default;
        return false;
    }
}
