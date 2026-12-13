using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;

namespace Epic.Requests;

/// <summary>
/// Names one place where a value breaks a contract.
/// </summary>
/// <param name="Field">Path of the value, such as <c>input.fileName</c>.</param>
/// <param name="Reason">What is wrong with it, as the rest of a sentence that starts with the path.</param>
internal sealed record SchemaFault(string Field, string Reason);

/// <summary>
/// The JSON Schema of the input of one request type: generated from the input record, published in the contract,
/// and used to check every input.
/// </summary>
/// <remarks>
/// <para>
/// One document serves the contract and the check, so the check can be neither stricter nor weaker than what a
/// caller read. The check knows a closed set of keywords. A record whose schema needs another keyword is refused
/// when its request type is registered, and never checked by a rule that the check skips.
/// </para>
/// <para>
/// A contract has no null. A member of the record that may be null is published as a member that may be absent:
/// a value is given or the member is left out. An object accepts only the members that the record declares, and each of
/// them once, so a misspelt member is refused and not dropped, and no value is lost because another one follows it.
/// </para>
/// <para>
/// Immutable after construction and safe for concurrent checks.
/// </para>
/// </remarks>
internal sealed class InputSchema
{
    private static readonly HashSet<string> s_keywords = new(StringComparer.Ordinal)
    {
        "type", "properties", "required", "additionalProperties", "items", "enum", "description", "default"
    };

    /// <summary>
    /// What is wrong with a field that a request gives more than once, as the rest of a sentence that starts with its path.
    /// </summary>
    internal const string GivenTwice = "is given more than once. Give it once.";

    private InputSchema(JsonElement document) => Document = document;

    /// <summary>
    /// Gets the schema as a contract publishes it.
    /// </summary>
    internal JsonElement Document { get; }

    /// <summary>
    /// Generates the schema of an input record.
    /// </summary>
    /// <param name="input">The record type that the input of a request type is read into.</param>
    /// <param name="descriptions">
    /// The text a model reads for a member, by the path of the member below the input, such as <c>fileName</c> or
    /// <c>mainPage.title</c>.
    /// </param>
    /// <returns>The schema.</returns>
    /// <exception cref="InvalidOperationException">
    /// The type is not an object with members, its schema needs a keyword that the check does not know, or a
    /// description names a member that the record does not have.
    /// </exception>
    internal static InputSchema Of(Type input, IReadOnlyDictionary<string, string> descriptions)
    {
        JsonNode node = RequestJson.Input.GetJsonSchemaAsNode(input, new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true });
        if (node is not JsonObject root || root["properties"] is not JsonObject)
        {
            throw new InvalidOperationException($"The input type '{input.Name}' of a request type must be a record with members.");
        }

        var described = new HashSet<string>(StringComparer.Ordinal);
        Normalize(root, "", input, descriptions, described);
        string[] unknown = [.. descriptions.Keys.Where(path => !described.Contains(path)).Order(StringComparer.Ordinal)];
        return unknown.Length == 0
            ? new(JsonSerializer.SerializeToElement(root))
            : throw new InvalidOperationException($"The input type '{input.Name}' has no member '{string.Join("', '", unknown)}' to describe.");
    }

    /// <summary>
    /// Checks a value against the schema.
    /// </summary>
    /// <param name="value">The value a caller sent.</param>
    /// <param name="root">The path that names the value itself in a fault, such as <c>input</c>.</param>
    /// <returns>One fault for each place where the value breaks the schema; empty when it has the declared shape.</returns>
    internal IReadOnlyList<SchemaFault> Check(JsonElement value, string root)
    {
        var faults = new List<SchemaFault>();
        Check(Document, value, root, faults);
        return faults;
    }

    // Brings what the exporter of the runtime writes to the form of a contract, and refuses what the check cannot hold.
    private static void Normalize(JsonObject schema, string path, Type input, IReadOnlyDictionary<string, string> descriptions,
        HashSet<string> described)
    {
        string place = path.Length == 0 ? "the input" : $"'{path}'";
        if (schema.Select(member => member.Key).FirstOrDefault(keyword => !s_keywords.Contains(keyword)) is { } unsupported)
        {
            throw new InvalidOperationException(
                $"The schema of {place} of '{input.Name}' uses the keyword '{unsupported}', which the contract check does not know.");
        }

        if (schema["type"] is JsonArray types)
        {
            string[] named = [.. types.Select(type => type!.GetValue<string>()).Where(type => type != "null")];
            schema["type"] = named.Length == 1 ? named[0] : new JsonArray([.. named.Select(type => (JsonNode)type)]);
        }

        if (schema.ContainsKey("default") && schema["default"] is null)
        {
            schema.Remove("default");
        }

        if (descriptions.TryGetValue(path, out string? text))
        {
            schema["description"] = text;
            described.Add(path);
        }

        if (schema["properties"] is JsonObject members)
        {
            foreach ((string name, JsonNode? member) in members.ToArray())
            {
                string memberPath = path.Length == 0 ? name : $"{path}.{name}";
                Normalize(member as JsonObject ?? throw Untyped(memberPath, input), memberPath, input, descriptions, described);
            }

            schema["additionalProperties"] = false;
        }

        if (schema.ContainsKey("items"))
        {
            Normalize(schema["items"] as JsonObject ?? throw Untyped(path + "[]", input), path + "[]", input, descriptions, described);
        }
    }

    private static InvalidOperationException Untyped(string path, Type input) =>
        new($"The member '{path}' of '{input.Name}' accepts any value, which the contract check does not support. Give it a type.");

    private static void Check(JsonElement schema, JsonElement value, string path, List<SchemaFault> faults)
    {
        if (schema.TryGetProperty("type", out JsonElement type))
        {
            string[] types = type.ValueKind == JsonValueKind.Array
                ? [.. type.EnumerateArray().Select(entry => entry.GetString()!)]
                : [type.GetString()!];
            if (!types.Any(name => IsType(name, value)))
            {
                faults.Add(new(path, $"must be {string.Join(" or ", types.Select(Describe))}, but is {Kind(value)}."));
                return;
            }
        }

        if (schema.TryGetProperty("enum", out JsonElement choices) && !choices.EnumerateArray().Any(choice => JsonElement.DeepEquals(choice, value)))
        {
            faults.Add(new(path, $"must be one of {string.Join(", ", choices.EnumerateArray().Select(choice => choice.GetRawText()))}."));
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            CheckMembers(schema, value, path, faults);
        }
        else if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement items))
        {
            int index = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                Check(items, item, $"{path}[{index++}]", faults);
            }
        }
    }

    private static void CheckMembers(JsonElement schema, JsonElement value, string path, List<SchemaFault> faults)
    {
        if (schema.TryGetProperty("required", out JsonElement required))
        {
            faults.AddRange(required.EnumerateArray().Select(entry => entry.GetString()!)
                .Where(name => !value.TryGetProperty(name, out _))
                .Select(name => new SchemaFault($"{path}.{name}", "is required.")));
        }

        bool hasMembers = schema.TryGetProperty("properties", out JsonElement members);
        bool closed = schema.TryGetProperty("additionalProperties", out JsonElement others) && others.ValueKind == JsonValueKind.False;
        var given = new HashSet<string>(StringComparer.Ordinal);
        var repeated = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty member in value.EnumerateObject())
        {
            // JSON lets a name stand twice, and reading keeps the last value only. So the caller is asked which one is
            // meant. The name is told once, however often it stands there.
            if (!given.Add(member.Name))
            {
                if (repeated.Add(member.Name))
                {
                    faults.Add(new($"{path}.{member.Name}", GivenTwice));
                }
            }
            else if (hasMembers && members.TryGetProperty(member.Name, out JsonElement memberSchema))
            {
                Check(memberSchema, member.Value, $"{path}.{member.Name}", faults);
            }
            else if (closed)
            {
                faults.Add(new($"{path}.{member.Name}", "is not a field of this request type."));
            }
        }
    }

    private static bool IsType(string type, JsonElement value) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "number" => value.ValueKind == JsonValueKind.Number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        _ => false
    };

    private static string Describe(string type) => type switch
    {
        "string" => "a string",
        "integer" => "an integer",
        "number" => "a number",
        "boolean" => "a boolean",
        "object" => "an object",
        "array" => "a list",
        _ => type
    };

    private static string Kind(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => "a string",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "a list",
        _ => "null"
    };
}
