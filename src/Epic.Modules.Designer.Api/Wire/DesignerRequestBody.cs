using System.Text.Json;
using Epic.Requests;

namespace Epic.Modules.Designer.Api.Wire;

/// <summary>
/// The body of <c>POST /api/designer/v1/requests</c>: the six members of a typed request, as the tool
/// <c>designer_change</c> takes them, and nothing else.
/// </summary>
/// <remarks>
/// The body names no door and no asker: the route records the request as one of <see cref="RequestDoor.Http"/>, asked
/// by the signed-in subject. A body with any other member is refused.
/// </remarks>
/// <param name="Type">Name of the request type, such as <c>designer.save_domain</c>.</param>
/// <param name="Version">Version of the contract that the caller read.</param>
/// <param name="RequestId">ID of this request. The same ID with the same content is a repeat.</param>
/// <param name="Target">Address of what the request acts on.</param>
/// <param name="Input">The fields of the request type.</param>
/// <param name="Preconditions">What must hold, such as <c>expectedVersion</c>, as strings; absent or <see langword="null"/> for none.</param>
internal sealed record DesignerRequestBody(string Type, int Version, Guid RequestId, string Target, JsonElement Input,
    JsonElement? Preconditions = null)
{
    /// <summary>
    /// Gets the envelope that the pipeline takes.
    /// </summary>
    /// <returns>The envelope.</returns>
    internal RequestEnvelope Envelope() => new(Type, Version, RequestId, Target, Preconditions, Input);
}
