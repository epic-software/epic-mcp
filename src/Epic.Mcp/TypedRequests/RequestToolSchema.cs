using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Requests;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp.TypedRequests;

/// <summary>
/// Completes the definition of a tool that takes a typed request with what the registry of the installation decides.
/// </summary>
/// <remarks>
/// Every module that offers typed requests has one such tool. Its arguments are the members of a request and nothing
/// else. The schema lists the names of the request types, and declares the two members that hold JSON of the request
/// type as objects. What the description says is the module's own.
/// </remarks>
public static class RequestToolSchema
{
    /// <summary>
    /// Lists the names of the request types in the schema of a tool, and declares its preconditions and its input as objects.
    /// </summary>
    /// <remarks>
    /// An installation that offers no type lists no names: a schema has no empty enum, and the pipeline refuses every
    /// name as a type the installation does not offer.
    /// </remarks>
    /// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
    /// <param name="tool">The protocol definition of the tool, as the SDK generated it.</param>
    /// <param name="registry">The request types that the installation offers.</param>
    /// <param name="module">The name of the module as a message about a programming error names it, such as Index.</param>
    /// <exception cref="InvalidOperationException">
    /// The generated schema is no object, takes another argument than the members of a request, or lacks the text of one.
    /// </exception>
    public static void Declare<TServices>(Tool tool, RequestRegistry<TServices> registry, string module)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        if (JsonObject.Create(tool.InputSchema) is not { } schema || schema["properties"] is not JsonObject properties)
        {
            throw new InvalidOperationException($"{module} tool '{tool.Name}' must declare an object input schema.");
        }

        // The tool is one door for a request: its arguments are the members of a request and nothing else.
        if (!properties.Select(property => property.Key).ToHashSet(StringComparer.Ordinal).SetEquals(RequestEnvelope.Names.All))
        {
            throw new InvalidOperationException(
                $"{module} tool '{tool.Name}' must take the members of a request, {string.Join(", ", RequestEnvelope.Names.All)}, and no other argument.");
        }

        var type = new JsonObject { ["type"] = "string" };
        if (registry.TypeNames.Count > 0)
        {
            type["enum"] = new JsonArray([.. registry.TypeNames.Select(name => (JsonNode)name)]);
        }

        Redeclare(tool, module, properties, RequestEnvelope.Names.Type, type);
        Redeclare(tool, module, properties, RequestEnvelope.Names.Preconditions,
            new JsonObject { ["type"] = new JsonArray("object", "null"), ["default"] = null });
        Redeclare(tool, module, properties, RequestEnvelope.Names.Input, new JsonObject { ["type"] = "object" });
        tool.InputSchema = JsonSerializer.SerializeToElement(schema);
    }

    /// <summary>
    /// Says in plain words what the request types of an installation do, for the description of the tool.
    /// </summary>
    /// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
    /// <param name="registry">The request types that the installation offers.</param>
    /// <returns>
    /// The phrases of the types joined as a list, such as <c>create an index or add a document</c>, or
    /// <see langword="null"/> when the installation offers no type.
    /// </returns>
    public static string? Phrases<TServices>(RequestRegistry<TServices> registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        string[] phrases = [.. registry.Requests.Select(request => request.Text.Phrase).Distinct(StringComparer.Ordinal)];
        return phrases.Length switch
        {
            0 => null,
            1 => phrases[0],
            _ => $"{string.Join(", ", phrases[..^1])} or {phrases[^1]}"
        };
    }

    // Replaces the schema of one parameter and keeps the description that the documentation of the method gave it.
    private static void Redeclare(Tool tool, string module, JsonObject properties, string name, JsonObject declared)
    {
        if (properties[name] is not JsonObject generated || generated["description"] is not { } description)
        {
            throw new InvalidOperationException($"{module} tool '{tool.Name}' must describe its parameter '{name}'.");
        }

        declared["description"] = description.DeepClone();
        properties[name] = declared;
    }
}
