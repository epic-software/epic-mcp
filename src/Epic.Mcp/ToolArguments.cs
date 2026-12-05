using System.Globalization;
using System.Text.Json;

namespace Epic.Mcp;

/// <summary>
/// Checks tool call arguments against the input schema the tool advertises.
/// </summary>
/// <remarks>
/// The check reports what argument binding would reject without saying why: a missing required argument, an
/// argument the tool does not declare, and a value of the wrong JSON type at any depth. It does not enforce the
/// <c>required</c> list of a nested object or reject its unknown members, because binding accepts both and the
/// tool reports them in its own words. Schema parts the check does not understand are skipped, so it never
/// rejects a call that binding accepts. Stateless and safe for concurrent use.
/// </remarks>
public static class ToolArguments
{
    /// <summary>
    /// Limits one answer to the problems a caller can act on in a single retry.
    /// </summary>
    private const int MaxProblems = 8;

    private const string ExampleId = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

    /// <summary>
    /// Lists every way the supplied arguments break the tool's input schema.
    /// </summary>
    /// <param name="inputSchema">The JSON Schema object the tool lists as its input schema.</param>
    /// <param name="arguments">The arguments of one call by name; null means none were sent.</param>
    /// <returns>
    /// One caller-readable sentence per problem, at most eight, in schema order for missing arguments and then
    /// in call order. Empty when the arguments are acceptable. No sentence repeats an argument value.
    /// </returns>
    public static IReadOnlyList<string> Validate(JsonElement inputSchema, IEnumerable<KeyValuePair<string, JsonElement>>? arguments)
    {
        var problems = new List<string>();
        if (inputSchema.ValueKind != JsonValueKind.Object)
        {
            return problems;
        }

        Dictionary<string, JsonElement> supplied = arguments is null ? [] : new(arguments, StringComparer.Ordinal);
        if (inputSchema.TryGetProperty("required", out JsonElement required) && required.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement entry in required.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { } name && !supplied.ContainsKey(name))
                {
                    problems.Add($"'{name}' is required.");
                }
            }
        }

        if (!inputSchema.TryGetProperty("properties", out JsonElement properties) || properties.ValueKind != JsonValueKind.Object)
        {
            return Limit(problems);
        }

        string[] parameters = [.. properties.EnumerateObject().Select(property => property.Name)];
        foreach ((string name, JsonElement value) in supplied)
        {
            if (!properties.TryGetProperty(name, out JsonElement schema))
            {
                problems.Add(parameters.Length == 0
                    ? $"'{name}' is not a parameter of this tool; it takes no arguments."
                    : $"'{name}' is not a parameter of this tool. Its parameters are: {string.Join(", ", parameters)}.");
                continue;
            }

            Check(name, schema, value, problems);
        }

        return Limit(problems);
    }

    private static List<string> Limit(List<string> problems) =>
        problems.Count <= MaxProblems ? problems : problems.GetRange(0, MaxProblems);

    private static void Check(string path, JsonElement schema, JsonElement value, List<string> problems)
    {
        if (problems.Count >= MaxProblems || schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        bool hasChoices = schema.TryGetProperty("enum", out JsonElement choices) && choices.ValueKind == JsonValueKind.Array;
        if (hasChoices && value.ValueKind == JsonValueKind.Number)
        {
            // Binding also accepts the number of a named choice; the tool rejects a number that names none.
            return;
        }

        if (TryReadTypes(schema, out string[] types, out bool allowsNull))
        {
            string? format = schema.TryGetProperty("format", out JsonElement declared) && declared.ValueKind == JsonValueKind.String
                ? declared.GetString()
                : null;
            if (value.ValueKind == JsonValueKind.Null)
            {
                // Binding accepts null for text, objects and lists and leaves that judgment to the tool.
                if (!allowsNull && types.All(type => type is "integer" or "number" or "boolean" || (type == "string" && format == "uuid")))
                {
                    problems.Add($"'{path}' must be {Describe(types, format)}, not null.");
                }

                return;
            }

            if (!types.Any(type => Matches(type, format, value)))
            {
                problems.Add($"'{path}' must be {Describe(types, format)}; got {Kind(value, types)}.");
                return;
            }
        }

        if (hasChoices && value.ValueKind == JsonValueKind.String)
        {
            string?[] names = [.. choices.EnumerateArray().Where(choice => choice.ValueKind == JsonValueKind.String).Select(choice => choice.GetString())];
            if (names.Length > 0 && !names.Contains(value.GetString(), StringComparer.OrdinalIgnoreCase))
            {
                problems.Add($"'{path}' must be one of: {string.Join(", ", names)}.");
            }

            return;
        }

        if (value.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out JsonElement properties)
            && properties.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty member in value.EnumerateObject())
            {
                if (properties.TryGetProperty(member.Name, out JsonElement memberSchema))
                {
                    Check(path + "." + member.Name, memberSchema, member.Value, problems);
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement items))
        {
            int index = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                Check($"{path}[{index++}]", items, item, problems);
            }
        }
    }

    private static bool TryReadTypes(JsonElement schema, out string[] types, out bool allowsNull)
    {
        types = [];
        allowsNull = false;
        if (!schema.TryGetProperty("type", out JsonElement type))
        {
            return false;
        }

        if (type.ValueKind == JsonValueKind.String)
        {
            types = [type.GetString()!];
        }
        else if (type.ValueKind == JsonValueKind.Array && type.EnumerateArray().All(entry => entry.ValueKind == JsonValueKind.String))
        {
            types = [.. type.EnumerateArray().Select(entry => entry.GetString()!)];
        }

        // Null is judged apart from the other types.
        allowsNull = types.Contains("null");
        types = [.. types.Where(name => name != "null")];
        return types.Length > 0;
    }

    private static bool Matches(string type, string? format, JsonElement value) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String && (format != "uuid" || Guid.TryParseExact(value.GetString(), "D", out _)),
        // Binding reads a number from text as well, so text that holds a number is accepted here too.
        "integer" => value.ValueKind == JsonValueKind.Number
            ? value.TryGetInt64(out _) || value.TryGetUInt64(out _)
            : value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
        "number" => value.ValueKind == JsonValueKind.Number || (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out _)),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        _ => true
    };

    private static string Describe(string[] types, string? format) => string.Join(" or ", types.Select(type => type switch
    {
        "string" when format == "uuid" => "a UUID string such as " + ExampleId,
        "string" => "a string",
        "integer" => "an integer",
        "number" => "a number",
        "boolean" => "true or false",
        "object" => "an object",
        "array" => "a list",
        _ => "a value of type " + type
    }));

    // Names the kind of value received without repeating it, because an argument can hold a secret.
    private static string Kind(JsonElement value, string[] expected) => value.ValueKind switch
    {
        JsonValueKind.String when expected.Contains("string") => "a string that is not a UUID",
        JsonValueKind.String when expected.Any(type => type is "integer" or "number") => "a string that is not a number",
        JsonValueKind.String => "a string",
        JsonValueKind.Number when expected.Contains("integer") && !value.TryGetInt64(out _) && !value.TryGetUInt64(out _) => "a number that is not whole",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "a list",
        _ => "an unsupported value"
    };
}
