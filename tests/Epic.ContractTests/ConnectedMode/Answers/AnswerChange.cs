using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Epic.ContractTests.ConnectedMode.Answers;

/// <summary>
/// One change of one member of an answer, such as another ID or a value that is left out.
/// </summary>
/// <param name="Member">The path of the member, with <c>[]</c> for the first element of a list.</param>
/// <param name="Kind">What is changed, as <see cref="AnswerMembers"/> names it.</param>
/// <param name="Apply">Changes the object or the list that holds the member.</param>
internal sealed partial record AnswerChange(string Member, string Kind, Action<JsonObject> Apply)
{
    internal const string Null = "null";
    internal const string LeftOut = "left out";
    internal const string OtherValue = "another value";
    internal const string OtherType = "another type";
    internal const string Emptied = "emptied";
    internal const string Added = "a member it does not know";

    /// <summary>
    /// Lists every change of an answer. A list is changed in its first element.
    /// </summary>
    /// <param name="answer">The good answer.</param>
    /// <returns>The changes, each of one member.</returns>
    internal static IEnumerable<AnswerChange> Of(JsonObject answer) => Of(answer, "", static root => root);

    /// <summary>
    /// Lists the members of an answer by their name, and whether each has a value there.
    /// </summary>
    /// <param name="answer">The answer.</param>
    /// <returns>Each member of each object in it.</returns>
    internal static IEnumerable<(string Name, bool HasValue)> Members(JsonNode? answer) => answer switch
    {
        JsonObject record => record.SelectMany(static member => Members(member.Value).Prepend((member.Key, member.Value is not null))),
        JsonArray list => list.SelectMany(Members),
        _ => []
    };

    /// <summary>
    /// Applies this change to a copy of the answer.
    /// </summary>
    /// <param name="answer">The good answer, which stays as it is.</param>
    /// <returns>The changed copy.</returns>
    internal JsonObject ApplyTo(JsonObject answer)
    {
        JsonObject copy = answer.DeepClone().AsObject();
        Apply(copy);
        return copy;
    }

    private static IEnumerable<AnswerChange> Of(JsonObject record, string path, Func<JsonObject, JsonObject> find)
    {
        yield return new(path.Length == 0 ? "the answer" : path, Added, root => find(root)["addedLater"] = "by a newer host");
        foreach ((string name, JsonNode? value) in record.ToArray())
        {
            string member = path.Length == 0 ? name : $"{path}.{name}";
            yield return new(member, LeftOut, root => find(root).Remove(name));
            if (value is not null)
            {
                yield return new(member, Null, root => find(root)[name] = null);
            }

            foreach (AnswerChange change in OfValue(value, member, root => find(root)[name]!, (root, changed) => find(root)[name] = changed))
            {
                yield return change;
            }
        }
    }

    private static IEnumerable<AnswerChange> OfValue(JsonNode? value, string member, Func<JsonObject, JsonNode> read, Action<JsonObject, JsonNode?> write)
    {
        switch (value)
        {
            case JsonObject inner:
                yield return new(member, OtherType, root => write(root, "text"));
                foreach (AnswerChange change in Of(inner, member, root => read(root).AsObject()))
                {
                    yield return change;
                }

                break;
            case JsonArray list:
                yield return new(member, OtherType, root => write(root, "text"));
                if (list.Count > 0)
                {
                    yield return new(member, Emptied, root => write(root, new JsonArray()));
                    yield return new($"{member}[]", Null, root => read(root).AsArray()[0] = null);
                    foreach (AnswerChange change in OfValue(list[0], $"{member}[]", root => read(root).AsArray()[0]!,
                        (root, changed) => read(root).AsArray()[0] = changed))
                    {
                        yield return change;
                    }
                }

                break;
            case JsonValue single:
                yield return new(member, OtherType, root => write(root, single.GetValueKind() == JsonValueKind.String ? 7 : "text"));
                yield return new(member, OtherValue, root => write(root, Other(single)));
                break;
            default:
                break;
        }
    }

    // Another value of the same form, so that only its meaning is wrong.
    private static JsonNode Other(JsonValue value) => value.GetValueKind() switch
    {
        JsonValueKind.True => false,
        JsonValueKind.False => true,
        JsonValueKind.Number => long.Parse(value.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture) + 1,
        _ => value.GetValue<string>() switch
        {
            var id when Guid.TryParseExact(id, "D", out _) => "20000000-0000-0000-0000-0000000000ff",
            var id when DocumentIdForm().IsMatch(id) => "zzzzzzzz",
            var time when DateTimeOffset.TryParse(time, System.Globalization.CultureInfo.InvariantCulture, out _) && time.Length > 10 => "2001-01-01T00:00:00+00:00",
            var date when DateOnly.TryParse(date, System.Globalization.CultureInfo.InvariantCulture, out _) => "2001-01-01",
            var text => text + " changed"
        }
    };

    [GeneratedRegex("^[0-9a-hjkmnp-tv-z]{8}$")]
    private static partial Regex DocumentIdForm();
}
