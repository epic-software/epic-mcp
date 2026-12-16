using System.Reflection;
using System.Text.Json;
using Epic.Designer.Contracts;
using Epic.Mcp;

namespace Epic.Modules.Designer.Requests;

/// <summary>
/// Collects the text of the fields of one request type from the texts that the Designer tools give the same members.
/// </summary>
/// <remarks>
/// A field of a request has the name of the member of the contract record that the tools take, so a model reads the
/// same guidance at both doors. A record of the contracts inside an input is described member by member, as deep as
/// it goes, with the path that the schema of a request names it by, such as <c>narrative.interaction.trigger</c> or
/// <c>steps[].label</c>. A text that only fits a request is given by <see cref="With"/>.
/// </remarks>
internal sealed class RequestFieldTexts
{
    private static readonly Assembly s_contracts = typeof(DomainInput).Assembly;
    private readonly Dictionary<(Type Record, string Member), string> _known = [];
    private readonly Dictionary<string, string> _fields = new(StringComparer.Ordinal);

    /// <summary>
    /// Starts the texts of one request type.
    /// </summary>
    /// <param name="tables">The tables of the tools whose texts the fields take.</param>
    internal RequestFieldTexts(params SchemaDescriptions[] tables)
    {
        foreach (KeyValuePair<MemberInfo, string> entry in tables.SelectMany(table => table))
        {
            _known[(entry.Key.DeclaringType!, entry.Key.Name)] = entry.Value;
        }
    }

    /// <summary>
    /// Describes the members of a record with the texts of the members of the same name in a contract record.
    /// </summary>
    /// <param name="record">The record of the request whose members are described.</param>
    /// <param name="source">The contract record whose texts they take.</param>
    /// <param name="path">The path of the record below the input; empty for the input itself.</param>
    /// <returns>These texts, to go on.</returns>
    internal RequestFieldTexts From(Type record, Type source, string path = "")
    {
        foreach (PropertyInfo member in record.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            string memberPath = Join(path, JsonNamingPolicy.CamelCase.ConvertName(member.Name));
            if (_known.TryGetValue((source, member.Name), out string? text))
            {
                _fields[memberPath] = text;
            }

            (Type type, string itemPath) = member.PropertyType.IsArray
                ? (member.PropertyType.GetElementType()!, memberPath + "[]")
                : (member.PropertyType, memberPath);
            if (type.Assembly == s_contracts && type.IsClass)
            {
                From(type, type, itemPath);
            }
        }

        return this;
    }

    /// <summary>
    /// Gives the text of one member of a contract record in place of the text of the tools, for every field that
    /// <see cref="From"/> describes with it afterwards.
    /// </summary>
    /// <remarks>
    /// A request has no null: an optional member is left out. A tool text that tells a model to send null is replaced
    /// here, before the fields take it.
    /// </remarks>
    /// <param name="source">The contract record that declares the member.</param>
    /// <param name="member">The name of the member, as the record declares it.</param>
    /// <param name="text">The text.</param>
    /// <returns>These texts, to go on.</returns>
    internal RequestFieldTexts Instead(Type source, string member, string text)
    {
        _known[(source, member)] = text;
        return this;
    }

    /// <summary>
    /// Gives the text of one field, in place of any text it took.
    /// </summary>
    /// <param name="path">The path of the field below the input.</param>
    /// <param name="text">The text.</param>
    /// <returns>These texts, to go on.</returns>
    internal RequestFieldTexts With(string path, string text)
    {
        _fields[path] = text;
        return this;
    }

    /// <summary>
    /// Gets the texts by the path of the field.
    /// </summary>
    /// <returns>The texts.</returns>
    internal IReadOnlyDictionary<string, string> ToFields() => new Dictionary<string, string>(_fields, StringComparer.Ordinal);

    private static string Join(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";
}
