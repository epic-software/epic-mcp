using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace Epic.Mcp;

/// <summary>
/// Holds the text a model reads for the members of the records a module's tools take or return.
/// </summary>
/// <remarks>
/// <para>
/// The MCP SDK writes a tool's input and output schemas from the .NET types of its parameters and result. A record
/// from a contract or application project carries no text for the model: the module that exposes the record
/// supplies it here, and <see cref="SchemaOptions"/> writes it into the schema of every member the table names.
/// Tool and parameter descriptions on the module's own methods and records stay on those declarations.
/// </para>
/// <para>
/// Fill the table with a collection initializer, one entry per member:
/// <c>{ (RegisterFlag flag) => flag.FlagId, "Stable caller-generated Flag ID." }</c>. A member of a generic record
/// is named through any closed form of it and applies to every closed form. Fill a table once, before any tool
/// is created from it; reading it is then safe from any thread.
/// </para>
/// </remarks>
public sealed class SchemaDescriptions : IEnumerable<KeyValuePair<MemberInfo, string>>
{
    private const string DescriptionKeyword = "description";
    private readonly Dictionary<(Type Type, string Member), (MemberInfo Member, string Text)> _texts = [];
    private AIJsonSchemaCreateOptions? _schemaOptions;

    /// <summary>
    /// Gets the schema options that write this table's text into the schemas a tool is created with.
    /// </summary>
    /// <value>
    /// The SDK's default schema options with a transform that sets the description of each member the table
    /// names, replacing any description that was there.
    /// </value>
    public AIJsonSchemaCreateOptions SchemaOptions => _schemaOptions ??= AIJsonSchemaCreateOptions.Default with { TransformSchemaNode = Describe };

    /// <summary>
    /// Adds the text for one member of a record.
    /// </summary>
    /// <typeparam name="TRecord">The record that declares the member, or a closed form of a generic record.</typeparam>
    /// <param name="member">A lambda that reads the member, such as <c>(RegisterFlag flag) =&gt; flag.FlagId</c>.</param>
    /// <param name="text">The text a model reads for the member; not blank.</param>
    /// <exception cref="ArgumentNullException"><paramref name="member"/> or <paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="member"/> does not read a member, <paramref name="text"/> is blank, or the member already has
    /// text in this table.
    /// </exception>
    /// <exception cref="InvalidOperationException">The table was already used to create a schema.</exception>
    public void Add<TRecord>(Expression<Func<TRecord, object?>> member, string text)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (_schemaOptions is not null)
        {
            throw new InvalidOperationException("Schema descriptions cannot change after a tool schema was created from them.");
        }

        Expression body = member.Body is UnaryExpression { NodeType: ExpressionType.Convert } conversion ? conversion.Operand : member.Body;
        if (body is not MemberExpression { Member: { DeclaringType: { } declaring } read })
        {
            throw new ArgumentException("The lambda must read one member of the record.", nameof(member));
        }

        if (!_texts.TryAdd(Key(declaring, read.Name), (read, text)))
        {
            throw new ArgumentException($"{declaring.Name}.{read.Name} already has a description.", nameof(member));
        }
    }

    /// <summary>
    /// Adds every entry of another table, so a module can keep one table per group of records.
    /// </summary>
    /// <param name="other">The table to copy; it stays usable on its own.</param>
    /// <exception cref="ArgumentNullException"><paramref name="other"/> is null.</exception>
    /// <exception cref="ArgumentException">A member of <paramref name="other"/> already has text in this table.</exception>
    /// <exception cref="InvalidOperationException">This table was already used to create a schema.</exception>
    public void Add(SchemaDescriptions other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (_schemaOptions is not null)
        {
            throw new InvalidOperationException("Schema descriptions cannot change after a tool schema was created from them.");
        }

        foreach (KeyValuePair<(Type Type, string Member), (MemberInfo Member, string Text)> entry in other._texts)
        {
            if (!_texts.TryAdd(entry.Key, entry.Value))
            {
                throw new ArgumentException($"{entry.Value.Member.DeclaringType?.Name}.{entry.Value.Member.Name} already has a description.", nameof(other));
            }
        }
    }

    /// <summary>
    /// Lists every member that has text, with its text.
    /// </summary>
    /// <returns>The members in the order they were added.</returns>
    public IEnumerator<KeyValuePair<MemberInfo, string>> GetEnumerator() =>
        _texts.Values.Select(entry => KeyValuePair.Create(entry.Member, entry.Text)).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private static (Type Type, string Member) Key(Type declaring, string member) =>
        (declaring.IsConstructedGenericType ? declaring.GetGenericTypeDefinition() : declaring, member);

    private JsonNode Describe(AIJsonSchemaCreateContext context, JsonNode schema)
    {
        if (context.PropertyAttributeProvider is not MemberInfo { DeclaringType: { } declaring } member
            || !_texts.TryGetValue(Key(declaring, member.Name), out (MemberInfo Member, string Text) entry))
        {
            return schema;
        }

        // A schema of true accepts any value, as an empty object does; the object form can carry the text.
        JsonObject described = schema as JsonObject ?? [];
        described.Remove(DescriptionKeyword);
        described.Insert(0, DescriptionKeyword, entry.Text);
        return described;
    }
}
