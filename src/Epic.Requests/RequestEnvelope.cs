using System.Text.Json;

namespace Epic.Requests;

/// <summary>
/// One typed request, as a caller sends it: the same six fields for every request type.
/// </summary>
/// <remarks>
/// The envelope is what the pipeline takes, whoever the caller is. A tool hands over its arguments, and another
/// door, such as a route of an API, would hand over the same record. The pipeline assumes nothing about the fields
/// beyond their types: it looks the type up, reads the target and checks the input itself.
/// </remarks>
/// <param name="Type">Name of the request type, such as <c>index.add_document</c>.</param>
/// <param name="Version">Version of the contract that the caller read.</param>
/// <param name="RequestId">
/// ID of this request. The same ID with the same content is a repeat and returns the first result. The same ID
/// with other content is refused.
/// </param>
/// <param name="Target">Address of what the request acts on.</param>
/// <param name="Preconditions">What must hold, as the contract names it, or <see langword="null"/> for none.</param>
/// <param name="Input">The fields of the request type, as its contract gives them.</param>
public sealed record RequestEnvelope(string Type, int Version, Guid RequestId, string Target, JsonElement? Preconditions, JsonElement Input);
