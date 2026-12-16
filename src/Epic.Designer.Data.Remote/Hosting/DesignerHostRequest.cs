using System.Text.Json;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// The body of a typed request to the host: the six members that the tool <c>designer_change</c> takes, and the door
/// the request came through on this PC.
/// </summary>
/// <param name="Type">Name of the request type.</param>
/// <param name="Version">Version of the contract of the type.</param>
/// <param name="RequestId">ID of the request.</param>
/// <param name="Target">Address of what the request acts on.</param>
/// <param name="Preconditions">What must hold, or <see langword="null"/> for none.</param>
/// <param name="Input">The fields of the request type.</param>
/// <param name="Door">The name of the door, such as <c>model_tool</c>.</param>
internal sealed record DesignerHostRequest(string Type, int Version, Guid RequestId, string Target,
    IReadOnlyDictionary<string, string>? Preconditions, JsonElement Input, string Door);
