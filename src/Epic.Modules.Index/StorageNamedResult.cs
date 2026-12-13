using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Mcp;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Index;

/// <summary>
/// Adds to the result of an Index tool or resource the storage that answered its call.
/// </summary>
/// <remarks>
/// <para>
/// A connected installation has two sets of indexes, and a read that names no storage reaches the host. The member
/// tells a model which of the two it has in front of it, in the result itself, so it does not depend on what the
/// model remembers of the call or of the instructions.
/// </para>
/// <para>
/// The records that the tools return belong to the application layer, which a host shares and which knows no
/// storage. So the member is added to the JSON of the result and to the output schema of the tool, and not to a
/// record. It is the last member, after everything the record states.
/// </para>
/// </remarks>
internal static class StorageNamedResult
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
    /// <param name="value">The value that the operation returned.</param>
    /// <param name="storage">The storage that answered the call.</param>
    /// <returns>A result whose structured content and text block carry the value and the storage.</returns>
    /// <exception cref="InvalidOperationException">
    /// The JSON of the value is not an object or already has the member. This is a programming error and never a
    /// caller fault.
    /// </exception>
    internal static CallToolResult Ok<T>(T value, IndexStorage storage)
    {
        JsonElement named = Json(value, storage);
        return new() { StructuredContent = named, Content = [new TextContentBlock { Text = named.GetRawText() }] };
    }

    /// <summary>
    /// Builds the JSON of a successful result: the members of the value and then the storage.
    /// </summary>
    /// <typeparam name="T">The type of the value. Its JSON is an object without a member named storage.</typeparam>
    /// <param name="value">The value that the operation returned.</param>
    /// <param name="storage">The storage that answered the call.</param>
    /// <returns>The JSON that a tool returns as structured content and that a resource returns as its text.</returns>
    /// <exception cref="InvalidOperationException">
    /// The JSON of the value is not an object or already has the member. This is a programming error and never a
    /// caller fault.
    /// </exception>
    internal static JsonElement Json<T>(T value, IndexStorage storage)
    {
        // The plain result keeps the checks that every Epic result passes, such as the leading notice of third-party text.
        CallToolResult plain = ToolResults.Ok(value);
        if (plain.StructuredContent is not { ValueKind: JsonValueKind.Object } content || content.TryGetProperty(Member, out _))
        {
            throw new InvalidOperationException($"An Index result that names its storage must be a JSON object without a member '{Member}'.");
        }

        JsonObject stated = JsonObject.Create(content)!;
        stated.Add(Member, JsonSerializer.SerializeToNode(storage, ModuleContract.Json));
        return JsonSerializer.SerializeToElement(stated, ModuleContract.Json);
    }

    /// <summary>
    /// Declares the member in the output schema of a tool that takes a storage.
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
            throw new InvalidOperationException($"Index tool '{tool.Name}' must declare an object output schema without a member '{Member}'.");
        }

        properties.Add(Member, new JsonObject
        {
            ["description"] = Description,
            ["type"] = "string",
            ["enum"] = new JsonArray([.. Enum.GetValues<IndexStorage>().Select(storage => JsonSerializer.SerializeToNode(storage, ModuleContract.Json))])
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
