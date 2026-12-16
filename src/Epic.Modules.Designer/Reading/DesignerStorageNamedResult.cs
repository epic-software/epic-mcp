using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Adds to the result of a Designer read tool the storage that answered its call, as the read tools of Index do.
/// </summary>
/// <remarks>
/// A connected installation has two sets of models, and a read that names no storage reaches the host. The member
/// tells a model which of the two it has in front of it, in the result itself. It is the last member, after
/// everything the read states, and every result of a read tool has it, on every kind of installation.
/// </remarks>
internal static class DesignerStorageNamedResult
{
    /// <summary>
    /// Names the member that states the storage.
    /// </summary>
    internal const string Member = "storage";

    /// <summary>
    /// What a model reads for the member in the output schema of a tool.
    /// </summary>
    internal const string Description =
        "The storage that answered this call: connected for the host this installation is connected to, local for the database on this PC.";

    /// <summary>
    /// Builds a successful result that states the storage after the members of the value.
    /// </summary>
    /// <typeparam name="T">The type of the value. Its JSON is an object without a member named storage.</typeparam>
    /// <param name="value">What the read returned.</param>
    /// <param name="storage">The storage that answered the call.</param>
    /// <returns>A result whose structured content and text block carry the value and the storage.</returns>
    /// <exception cref="InvalidOperationException">
    /// The JSON of the value is not an object or already has the member. This is a programming error and never a
    /// caller fault.
    /// </exception>
    internal static CallToolResult Ok<T>(T value, DesignerStorage storage)
    {
        JsonElement named = ToolResults.JsonWith(value, Member, storage);
        return new() { StructuredContent = named, Content = [new TextContentBlock { Text = named.GetRawText() }] };
    }

    /// <summary>
    /// Declares the member in the output schema of a read tool.
    /// </summary>
    /// <param name="tool">The tool as the server lists it. Its output schema describes an object.</param>
    /// <exception cref="InvalidOperationException">
    /// The tool declares no output schema, or its schema lists no properties or already lists the member. This is a
    /// programming error and stops the start of the server.
    /// </exception>
    internal static void Declare(Tool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (tool.OutputSchema is not { ValueKind: JsonValueKind.Object } declared
            || JsonObject.Create(declared) is not { } schema
            || schema["properties"] is not JsonObject properties
            || properties.ContainsKey(Member))
        {
            throw new InvalidOperationException($"Designer tool '{tool.Name}' must declare an object output schema without a member '{Member}'.");
        }

        properties.Add(Member, new JsonObject
        {
            ["description"] = Description,
            ["type"] = "string",
            ["enum"] = new JsonArray([.. Enum.GetValues<DesignerStorage>().Select(storage => JsonSerializer.SerializeToNode(storage, ModuleContract.Json))])
        });
        if (schema["required"] is JsonArray required)
        {
            required.Add(Member);
        }
        else
        {
            schema["required"] = new JsonArray(Member);
        }

        tool.OutputSchema = JsonSerializer.SerializeToElement(schema, ModuleContract.Json);
    }
}
