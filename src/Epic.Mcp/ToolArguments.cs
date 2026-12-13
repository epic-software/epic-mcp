using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using ModelContextProtocol;

namespace Epic.Mcp;

/// <summary>
/// Checks tool call arguments against the input schema the tool advertises.
/// </summary>
/// <remarks>
/// The check reports what argument binding would reject without saying why: a missing required argument, an
/// argument the tool does not declare, and a value of the wrong JSON type at any depth. It also holds a call to
/// the two constraints a tool declares in its schema and binding does not enforce: a value that is none of the
/// names an <c>enum</c> lists, and a number outside a declared <c>minimum</c> or <c>maximum</c>. A listed name
/// passes in another letter case and with spaces around it, where binding reads it so. A number, a number as text and
/// a comma-separated list of names do not pass, although binding reads each as a member of an enumeration: the
/// schema lists no number, and the member that a number selects follows the order of the members in the code.
/// So a caller that fills in zero does not choose what the first member happens to be. A parameter that the tool
/// marks with <see cref="ResolvedByToolAttribute"/> takes any text, because the tool resolves its names itself. A
/// schema says <c>integer</c> for a whole number of every width, so the check takes the width from the method of the
/// tool and reports a number that the parameter, or a member below it, cannot hold. Text with the format
/// <c>uuid</c>, <c>date</c> or <c>date-time</c> must be text that binding reads into the type of the parameter or the
/// member. A date and time must state its offset as well: the schema asks for one, and binding would read a time
/// without an offset in the time zone of this PC, which no caller was told. In a nested object it reports a
/// missing member only when the type that binding reads it into cannot be read without it. It does not enforce the
/// rest of the <c>required</c> list there, because binding reads the object without it and the tool reports what it
/// misses in its own words. Other schema rules are left to binding and the tool.
/// <para>
/// A schema writes a type out once and refers to it everywhere else it is used, such as the page of a subpage in a
/// dossier draft. The check follows such a reference, so every rule holds at each place the type is used. A reference
/// that leads nowhere leaves the value to binding.
/// </para>
/// <para>
/// A member of a nested object that the schema does not know is dropped by binding, and nobody reports it. The check
/// refuses it for a parameter that the tool marks with <see cref="KnownMembersOnlyAttribute"/>, whose loss would change
/// what is stored, and names its path and the members that come nearest. Everywhere else it passes.
/// </para>
/// <para>
/// A name means here what it means to binding. A parameter is found by its own spelling only, so another letter case is
/// an unknown argument. A member of a nested object is found in any letter case, so every rule above holds for it in any
/// letter case too, and a problem names it as the schema spells it.
/// </para>
/// <para>
/// JSON takes half of a surrogate pair as an escape. Such text cannot be read, here or by binding, so it is reported
/// wherever the schema of the tool describes the value. Stateless and safe for concurrent use.
/// </para>
/// </remarks>
public static class ToolArguments
{
    /// <summary>
    /// Limits one answer to the problems a caller can act on in a single retry.
    /// </summary>
    private const int MaxProblems = 8;

    // How many references may follow one another. A schema has one at a time, so more than a few go round in a circle.
    private const int MaximumReferences = 8;

    // How many letters a misspelt name may differ from the name it is taken for.
    private const int MaximumSlips = 3;

    private const string Uuid = "uuid";
    private const string Date = "date";
    private const string DateAndTime = "date-time";

    private const string ExampleId = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";
    private const string ExampleDate = "2026-12-01";
    private const string ExampleTime = "2026-12-01T09:30:00+01:00";

    private const string NotText = "that is not valid Unicode, such as half of a surrogate pair.";

    // How binding compares the name of a member of a nested object with the names of the type it reads the object into.
    // Every comparison of such a name goes through this one, so the check never sees another member than binding does.
    private static readonly StringComparer s_memberNames =
        McpJsonUtilities.DefaultOptions.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// Lists argument shape errors the preflight can identify.
    /// </summary>
    /// <param name="inputSchema">The JSON Schema object the tool lists as its input schema.</param>
    /// <param name="arguments">The arguments of one call by name; null means none were sent.</param>
    /// <param name="method">
    /// The method that the arguments are bound to, which tells how wide each whole number is and which spellings of
    /// a name are read; null when it is not known, and then neither is checked.
    /// </param>
    /// <returns>
    /// One caller-readable sentence per problem, at most eight, in schema order for missing arguments and then
    /// in call order. Empty when the preflight identifies no errors. No sentence repeats an argument value.
    /// </returns>
    public static IReadOnlyList<string> Validate(JsonElement inputSchema, IEnumerable<KeyValuePair<string, JsonElement>>? arguments,
        MethodInfo? method = null)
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
        ParameterInfo[] bound = method?.GetParameters() ?? [];
        foreach ((string name, JsonElement value) in supplied)
        {
            if (!properties.TryGetProperty(name, out JsonElement schema))
            {
                problems.Add(parameters.Length == 0
                    ? $"'{name}' is not a parameter of this tool; it takes no arguments."
                    : $"'{name}' is not a parameter of this tool. Its parameters are: {string.Join(", ", parameters)}.");
                continue;
            }

            ParameterInfo? parameter = Array.Find(bound, candidate => candidate.Name == name);
            Check(inputSchema, name, schema, value, parameter?.ParameterType, problems,
                anyName: parameter?.IsDefined(typeof(ResolvedByToolAttribute), inherit: false) is true,
                ignored: parameter?.GetCustomAttribute<KnownMembersOnlyAttribute>(inherit: false)?.Ignored);
        }

        return Limit(problems);
    }

    private static List<string> Limit(List<string> problems) =>
        problems.Count <= MaxProblems ? problems : problems.GetRange(0, MaxProblems);

    // The type is what binding reads the value into, or null when that is not known. With any name, the names that the
    // schema lists are not judged, because the tool resolves them. A list of ignored members, also an empty one, says
    // that every other member of an object must be one that the schema knows, here and below. Null says that none need be.
    private static void Check(JsonElement root, string path, JsonElement declaredAs, JsonElement value, Type? type, List<string> problems,
        bool anyName = false, IReadOnlyList<string>? ignored = null)
    {
        JsonElement schema = Followed(root, declaredAs);
        if (problems.Count >= MaxProblems || schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (!IsReadable(value))
        {
            problems.Add($"'{path}' holds text {NotText}");
            return;
        }

        if (TryReadTypes(schema, out string[] types, out bool allowsNull))
        {
            string? format = schema.TryGetProperty("format", out JsonElement declared) && declared.ValueKind == JsonValueKind.String
                ? declared.GetString()
                : null;
            if (value.ValueKind == JsonValueKind.Null)
            {
                // Binding accepts null for text, objects and lists and leaves that judgment to the tool. It accepts none
                // for a value of another type that the code does not let be null.
                if (!allowsNull && !TakesNull(type)
                    && types.All(name => name is "integer" or "number" or "boolean" || (name == "string" && format is Uuid or Date or DateAndTime)))
                {
                    problems.Add($"'{path}' must be {Describe(types, format)}, not null.");
                }

                return;
            }

            if (!types.Any(name => Matches(name, format, value, type)))
            {
                problems.Add($"'{path}' must be {Describe(types, format)}; got {Kind(value, types, format)}.");
                return;
            }
        }

        if (!anyName && schema.TryGetProperty("enum", out JsonElement choices) && Names(choices) is { Length: > 0 } allowed
            && !(IsName(allowed, value) && (!IsEnumeration(type) || IsReadInto(type, value))))
        {
            problems.Add($"'{path}' must be one of: {string.Join(", ", allowed)}.");
            return;
        }

        if (OutOfRange(schema, value) is { } range)
        {
            problems.Add($"'{path}' must be {range}.");
            return;
        }

        if (WidthOf(type) is { } width && WholeNumber(value) is { } number && (number < width.Low || number > width.High))
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"'{path}' must be between {width.Low} and {width.High}."));
            return;
        }

        if (value.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out JsonElement properties)
            && properties.ValueKind == JsonValueKind.Object)
        {
            CheckMembers(root, path, properties, value, type, problems, ignored);
        }
        else if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement items))
        {
            int index = 0;
            Type? itemType = type is null ? null : McpJsonUtilities.DefaultOptions.GetTypeInfo(type).ElementType;
            foreach (JsonElement item in value.EnumerateArray())
            {
                Check(root, $"{path}[{index++}]", items, item, itemType, problems, ignored: ignored);
            }
        }
    }

    // The schema that a reference leads to, or the schema itself when it is none or leads nowhere.
    private static JsonElement Followed(JsonElement root, JsonElement schema)
    {
        for (int followed = 0; followed < MaximumReferences; followed++)
        {
            if (schema.ValueKind != JsonValueKind.Object || !schema.TryGetProperty("$ref", out JsonElement reference)
                || reference.ValueKind != JsonValueKind.String || At(root, reference.GetString()!) is not { } target)
            {
                return schema;
            }

            schema = target;
        }

        return schema;
    }

    // What a JSON pointer such as #/properties/draft/properties/mainPage names, or null when it names nothing here.
    private static JsonElement? At(JsonElement root, string pointer)
    {
        if (pointer is not ['#', .. string path] || (path.Length > 0 && path[0] != '/'))
        {
            return null;
        }

        JsonElement found = root;
        foreach (string escaped in path.Split('/').Skip(1))
        {
            string name = Uri.UnescapeDataString(escaped).Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (found.ValueKind == JsonValueKind.Object && found.TryGetProperty(name, out JsonElement member))
            {
                found = member;
            }
            else if (found.ValueKind == JsonValueKind.Array && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                && index < found.GetArrayLength())
            {
                found = found[index];
            }
            else
            {
                return null;
            }
        }

        return found;
    }

    private static void CheckMembers(JsonElement root, string path, JsonElement properties, JsonElement value, Type? type, List<string> problems,
        IReadOnlyList<string>? ignored)
    {
        (string? Name, JsonElement Value)[] given = [.. value.EnumerateObject().Select(member => (NameOf(member), member.Value))];
        problems.AddRange(RequiredBy(type).Where(name => !Array.Exists(given, member => s_memberNames.Equals(member.Name, name)))
            .Select(name => $"'{path}.{name}' is required."));
        // A member that is given twice, in one spelling or in two, is read twice by binding, so each of them is checked.
        foreach ((string? name, JsonElement member) in given)
        {
            if (problems.Count >= MaxProblems)
            {
                return;
            }

            if (name is null)
            {
                problems.Add($"'{path}' has a member with a name {NotText}");
            }
            else if (Declared(properties, name) is { } declared)
            {
                // What may be ignored belongs to the object itself. Below it nothing is.
                Check(root, $"{path}.{declared.Name}", declared.Value, member, MemberOf(type, name), problems, ignored: ignored is null ? null : []);
            }
            else if (ignored is not null && !ignored.Contains(name, s_memberNames))
            {
                problems.Add($"'{path}.{name}' is not a member that this tool knows. {Nearest(properties, name)}");
            }
        }
    }

    // Names the members of an object that a misspelt name may stand for, or all of them when none comes near.
    private static string Nearest(JsonElement properties, string name)
    {
        string[] known = [.. properties.EnumerateObject().Select(property => property.Name)];
        string[] near = [.. known.Where(candidate => IsNear(candidate, name))];
        return near.Length > 0 ? $"Did you mean {string.Join(" or ", near)}?" : $"The members there are: {string.Join(", ", known)}.";
    }

    // Two names are near when one holds the other, such as page and pageId, or when they differ in few letters. The letter
    // case counts for nothing, because binding does not look at it either.
    private static bool IsNear(string known, string given) =>
        (Math.Min(known.Length, given.Length) > 2
            && (known.Contains(given, StringComparison.OrdinalIgnoreCase) || given.Contains(known, StringComparison.OrdinalIgnoreCase)))
        || (Math.Abs(known.Length - given.Length) <= MaximumSlips && Slips(known, given) <= Math.Min(MaximumSlips, (known.Length + 1) / 3));

    // The number of letters to add, leave out or replace to write one name as the other.
    private static int Slips(string known, string given)
    {
        int[] previous = [.. Enumerable.Range(0, given.Length + 1)];
        foreach ((int row, char letter) in known.Index())
        {
            int[] current = new int[given.Length + 1];
            current[0] = row + 1;
            for (int column = 0; column < given.Length; column++)
            {
                int replaced = previous[column] + (char.ToUpperInvariant(letter) == char.ToUpperInvariant(given[column]) ? 0 : 1);
                current[column + 1] = Math.Min(replaced, Math.Min(previous[column + 1], current[column]) + 1);
            }

            previous = current;
        }

        return previous[^1];
    }

    // The member that a schema declares under a name, or null when it declares none. A name in the spelling of the schema
    // wins, for a schema that tells two names apart by letter case only.
    private static JsonProperty? Declared(JsonElement properties, string name)
    {
        JsonProperty? found = null;
        foreach (JsonProperty property in properties.EnumerateObject())
        {
            if (property.Name == name)
            {
                return property;
            }

            if (found is null && s_memberNames.Equals(property.Name, name))
            {
                found = property;
            }
        }

        return found;
    }

    // The name of a member, or null when its escapes spell no text. The name is decoded only when it is read.
    private static string? NameOf(JsonProperty member)
    {
        try
        {
            return member.Name;
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            return null;
        }
    }

    // Whether a value is no string, or a string that can be decoded. Only an escape can spell half of a surrogate pair, so
    // a string without one, such as the content of a whole file in base64, is not decoded here.
    private static bool IsReadable(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || JsonMarshal.GetRawUtf8Value(value).IndexOf("\\u"u8) < 0)
        {
            return true;
        }

        try
        {
            _ = value.GetString();
            return true;
        }
        catch (InvalidOperationException error) when (error is not ObjectDisposedException)
        {
            return false;
        }
    }

    // The names an enum lists, or none when it lists anything else than names and null: only names are judged here.
    private static string[] Names(JsonElement choices) =>
        choices.ValueKind == JsonValueKind.Array
            && choices.EnumerateArray().All(choice => choice.ValueKind is JsonValueKind.String or JsonValueKind.Null)
            ? [.. choices.EnumerateArray().Where(choice => choice.ValueKind == JsonValueKind.String).Select(choice => choice.GetString()!)]
            : [];

    // Binding reads a member of an enumeration from its name in any letter case and with spaces around it. It also reads
    // one from a number, from a number as text and from a list of names. Those are no name that the schema lists.
    private static bool IsName(string[] allowed, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => allowed.Contains(value.GetString()!.Trim(), StringComparer.OrdinalIgnoreCase),
        JsonValueKind.Number => false,
        _ => true
    };

    // Binding reads the name that a member of an enumeration declares for JSON in its own letter case only, so the
    // converter decides whether a listed name in another spelling is read.
    private static bool IsEnumeration([NotNullWhen(true)] Type? type) => type is not null && (Nullable.GetUnderlyingType(type) ?? type).IsEnum;

    // Whether binding reads a value into a type. The answer is that of binding itself, and not of a rule that copies it.
    private static bool IsReadInto(Type type, JsonElement value)
    {
        try
        {
            value.Deserialize(type, McpJsonUtilities.DefaultOptions);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // Returns the range a number must be in when it is outside it, or null when it is inside or the schema declares none.
    private static string? OutOfRange(JsonElement schema, JsonElement value)
    {
        double number;
        if (value.ValueKind == JsonValueKind.Number)
        {
            number = value.GetDouble();
        }
        else if (value.ValueKind != JsonValueKind.String
            || !double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
        {
            return null;
        }

        JsonElement? minimum = schema.TryGetProperty("minimum", out JsonElement lower) && lower.ValueKind == JsonValueKind.Number ? lower : null;
        JsonElement? maximum = schema.TryGetProperty("maximum", out JsonElement upper) && upper.ValueKind == JsonValueKind.Number ? upper : null;
        if ((minimum is null || number >= minimum.Value.GetDouble()) && (maximum is null || number <= maximum.Value.GetDouble()))
        {
            return null;
        }

        return (minimum, maximum) switch
        {
            ({ } low, { } high) => $"between {low.GetRawText()} and {high.GetRawText()}",
            ({ } low, null) => $"at least {low.GetRawText()}",
            (null, { } high) => $"at most {high.GetRawText()}",
            _ => null
        };
    }

    // The type that binding reads a member of an object into, or null when the type of the object is not known or has no such member.
    private static Type? MemberOf(Type? type, string name) => type is null
        ? null
        : McpJsonUtilities.DefaultOptions.GetTypeInfo(type).Properties.FirstOrDefault(member => s_memberNames.Equals(member.Name, name))?.PropertyType;

    // The members without which binding does not read an object into its type, or none when the type is not known.
    private static IEnumerable<string> RequiredBy(Type? type) => type is null
        ? []
        : McpJsonUtilities.DefaultOptions.GetTypeInfo(type).Properties.Where(member => member.IsRequired).Select(member => member.Name);

    // The whole numbers that a type holds, or null for a type that is no whole number.
    private static (Int128 Low, Int128 High)? WidthOf(Type? type) =>
        Type.GetTypeCode(type is null ? null : Nullable.GetUnderlyingType(type) ?? type) switch
        {
            TypeCode.SByte => (sbyte.MinValue, sbyte.MaxValue),
            TypeCode.Byte => (byte.MinValue, byte.MaxValue),
            TypeCode.Int16 => (short.MinValue, short.MaxValue),
            TypeCode.UInt16 => (ushort.MinValue, ushort.MaxValue),
            TypeCode.Int32 => (int.MinValue, int.MaxValue),
            TypeCode.UInt32 => (uint.MinValue, uint.MaxValue),
            TypeCode.Int64 => (long.MinValue, long.MaxValue),
            TypeCode.UInt64 => (ulong.MinValue, ulong.MaxValue),
            _ => null
        };

    // The whole number that a value holds as a number or as text, or null when it holds none. Binding reads no fraction and
    // no exponent as a whole number, also when the value is whole, and no text with spaces around the number.
    private static Int128? WholeNumber(JsonElement value) =>
        Int128.TryParse(value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText(), NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out Int128 number) ? number : null;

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

    // The parser of the platform also reads text with white space around it and with a prefix or a sign inside a group.
    // Binding reads none of those, so only text that is written back the same is a UUID here.
    private static bool IsUuid(string? text) =>
        Guid.TryParseExact(text, "D", out Guid id) && string.Equals(id.ToString("D"), text, StringComparison.OrdinalIgnoreCase);

    // Whether text has the form that its format stands for. A type that is not known is the one that the format is written for.
    private static bool IsOfFormat(string? format, JsonElement value, Type? type) => format switch
    {
        Uuid => IsUuid(value.GetString()),
        Date => IsReadInto(type ?? typeof(DateOnly), value),
        DateAndTime => IsReadInto(type ?? typeof(DateTimeOffset), value) && (!NeedsOffset(type) || HasOffset(value.GetString()!)),
        _ => true
    };

    // Binding reads a date and time without an offset as one in the time zone of this PC, and only into this type.
    private static bool NeedsOffset(Type? type) => type is null || (Nullable.GetUnderlyingType(type) ?? type) == typeof(DateTimeOffset);

    // Asked of text that binding reads as a date and time. The offset stands behind the time, as Z or with its sign.
    private static bool HasOffset(string text)
    {
        int time = text.IndexOf('T', StringComparison.Ordinal);
        return time >= 0 && text.AsSpan(time).IndexOfAny('Z', '+', '-') >= 0;
    }

    // Whether binding reads null into a type; false when the type is not known.
    private static bool TakesNull(Type? type) => type is not null && (!type.IsValueType || Nullable.GetUnderlyingType(type) is not null);

    private static bool Matches(string type, string? format, JsonElement value, Type? bound) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String && IsOfFormat(format, value, bound),
        // Binding reads a number from text as well, so text that holds a number is accepted here too.
        "integer" => value.ValueKind is JsonValueKind.Number or JsonValueKind.String && WholeNumber(value) is not null,
        "number" => value.ValueKind == JsonValueKind.Number || (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out _)),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        _ => true
    };

    private static string Describe(string[] types, string? format) => string.Join(" or ", types.Select(type => type switch
    {
        "string" when format == Uuid => "a UUID string such as " + ExampleId,
        "string" when format == Date => "a date such as " + ExampleDate,
        "string" when format == DateAndTime => "a date and time with an offset such as " + ExampleTime,
        "string" => "a string",
        "integer" => "an integer",
        "number" => "a number",
        "boolean" => "true or false",
        "object" => "an object",
        "array" => "a list",
        _ => "a value of type " + type
    }));

    // Names the kind of value received without repeating it, because an argument can hold a secret.
    private static string Kind(JsonElement value, string[] expected, string? format) => value.ValueKind switch
    {
        JsonValueKind.String when expected.Contains("string") => format switch
        {
            Date => "a string that is not a date",
            DateAndTime => "a string that is not a date and time with an offset",
            _ => "a string that is not a UUID"
        },
        JsonValueKind.String when expected.Any(type => type is "integer" or "number") => "a string that is not a number",
        JsonValueKind.String => "a string",
        JsonValueKind.Number when expected.Contains("integer") && WholeNumber(value) is null => "a number that is not whole",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "a list",
        _ => "an unsupported value"
    };
}
