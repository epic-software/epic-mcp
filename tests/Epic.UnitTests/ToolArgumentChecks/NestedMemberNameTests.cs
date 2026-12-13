using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Epic.UnitTests.ToolArgumentChecks;

/// <summary>
/// Verifies that the check of tool arguments finds the member of a nested object by the name that binding finds it by.
/// Binding reads such a name in any letter case, so a rule that holds for one spelling holds for every other one.
/// </summary>
/// <remarks>
/// The schema and the types come from the method of a tool, as the server generates and passes them.
/// </remarks>
[Property("Boundary", "Unit")]
[Property("Requirement", "mcp-argument-errors")]
public sealed class NestedMemberNameTests
{
    private static readonly MethodInfo s_method = ((Action<ProbeDraft, string?>)Save).Method;
    private static readonly JsonElement s_schema = McpServerTool.Create(s_method, target: null).ProtocolTool.InputSchema;

    /// <summary>
    /// The kinds of weight of the probe.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ProbeWeight>))]
    internal enum ProbeWeight
    {
        /// <summary>The first one.</summary>
        Low,

        /// <summary>The second one.</summary>
        High
    }

    private static IReadOnlyList<string> Problems(string arguments)
    {
        using var document = JsonDocument.Parse(arguments);
        return ToolArguments.Validate(s_schema,
            document.RootElement.EnumerateObject().Select(property => KeyValuePair.Create(property.Name, property.Value)), s_method);
    }

    /// <summary>
    /// A value that a rule of the nested type refuses is refused in every spelling of its name: a name that is not
    /// listed, a number that the type does not hold, a wrong type and a missing member. The problem names the member as
    /// the schema spells it.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="expected">The one problem.</param>
    [Test]
    [Arguments("""{"draft":{"line":1,"weight":"1"}}""", "'draft.weight' must be one of: Low, High.")]
    [Arguments("""{"draft":{"line":1,"WEIGHT":"1"}}""", "'draft.weight' must be one of: Low, High.")]
    [Arguments("""{"draft":{"line":1,"Weight":"Middle"}}""", "'draft.weight' must be one of: Low, High.")]
    [Arguments("""{"draft":{"line":2147483648}}""", "'draft.line' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"draft":{"Line":2147483648}}""", "'draft.line' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"draft":{"line":1,"Line":2147483648}}""", "'draft.line' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"draft":{"line":1,"Title":5}}""", "'draft.title' must be a string; got a number.")]
    [Arguments("""{"draft":{"line":1,"Parts":[{"line":1},{"LINE":"x"}]}}""", "'draft.parts[1].line' must be an integer; got a string that is not a number.")]
    [Arguments("""{"draft":{}}""", "'draft.line' is required.")]
    [Arguments("""{"draft":{"line":1,"PARTS":[{}]}}""", "'draft.parts[0].line' is required.")]
    public async Task Validate_AMemberThatBreaksARule_IsRefusedInEverySpellingOfItsName(string arguments, string expected)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems(arguments);

        // Assert
        await Assert.That(string.Join(" ", actual)).IsEqualTo(expected);
    }

    /// <summary>
    /// A number does not choose a member of an enumeration, whatever the letter case of the name that it is given for.
    /// Binding would read it as the member at that place in the code.
    /// </summary>
    /// <param name="name">The spelling of the name.</param>
    [Test]
    [Arguments("weight")]
    [Arguments("Weight")]
    [Arguments("WEIGHT")]
    public async Task Validate_ANumberForAListedName_IsRefusedInEverySpellingOfTheMember(string name)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems($$$"""{"draft":{"line":1,"{{{name}}}":1}}""");

        // Assert
        await Assert.That(actual.Count).IsEqualTo(1);
        await Assert.That(actual[0]).StartsWith("'draft.weight' must be ");
    }

    /// <summary>
    /// A member that binding finds under another spelling is not reported as missing, and its value passes. The same
    /// text is read here with the rules of binding, so the two cannot drift apart. A name that no member has is left to
    /// the tool.
    /// </summary>
    /// <param name="draft">The nested object.</param>
    [Test]
    [Arguments("""{"line":7,"weight":"High"}""")]
    [Arguments("""{"Line":7,"Weight":"High"}""")]
    [Arguments("""{"LINE":7,"WEIGHT":" high "}""")]
    [Arguments("""{"LINE":"7","Weight":"High","unknownMember":1}""")]
    public async Task Validate_AMemberThatBindingFinds_IsFound(string draft)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems($$"""{"draft":{{draft}}}""");
        ProbeDraft? bound = JsonSerializer.Deserialize<ProbeDraft>(draft, McpJsonUtilities.DefaultOptions);

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That((bound!.Line, bound.Weight)).IsEqualTo((7, ProbeWeight.High));
    }

    /// <summary>
    /// The name of a parameter is read in its own spelling only, so another one is an unknown argument.
    /// </summary>
    [Test]
    public async Task Validate_AParameterInAnotherLetterCase_IsUnknown()
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems("""{"Draft":{"line":1}}""");

        // Assert
        await Assert.That(string.Join(" ", actual))
            .IsEqualTo("'draft' is required. 'Draft' is not a parameter of this tool. Its parameters are: draft, note.");
    }

    /// <summary>
    /// Half of a surrogate pair is a valid escape in JSON and no text. Neither the check nor binding can read it, so it
    /// is reported in a value and in a name, and a whole pair passes.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="expected">The one problem, or nothing.</param>
    [Test]
    [Arguments("""{"draft":{"line":1},"note":"a \ud800"}""", "'note' holds text that is not valid Unicode, such as half of a surrogate pair.")]
    [Arguments("""{"draft":{"line":1,"Title":"\udc00"}}""", "'draft.title' holds text that is not valid Unicode, such as half of a surrogate pair.")]
    [Arguments("""{"draft":{"line":1,"weight":"\ud800"}}""", "'draft.weight' holds text that is not valid Unicode, such as half of a surrogate pair.")]
    [Arguments("""{"draft":{"line":1,"\ud800":1}}""", "'draft' has a member with a name that is not valid Unicode, such as half of a surrogate pair.")]
    [Arguments("""{"draft":{"line":1,"title":"😀"}}""", "")]
    public async Task Validate_TextThatIsNotValidUnicode_IsReported(string arguments, string expected)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems(arguments);

        // Assert
        await Assert.That(string.Join(" ", actual)).IsEqualTo(expected);
    }

    private static void Save(ProbeDraft draft, string? note = null)
    {
    }

    /// <summary>
    /// The nested object of the probe. Binding does not read it without its line.
    /// </summary>
    /// <param name="Line">A whole number of 32 bits that must be given.</param>
    /// <param name="Title">Any text.</param>
    /// <param name="Weight">One of the listed names.</param>
    /// <param name="Parts">More objects with a line.</param>
    internal sealed record ProbeDraft([property: JsonRequired] int Line, string? Title = null, ProbeWeight Weight = ProbeWeight.Low,
        ProbePart[]? Parts = null);

    /// <summary>
    /// An object in a list of the nested object.
    /// </summary>
    /// <param name="Line">A whole number of 32 bits that must be given.</param>
    internal sealed record ProbePart([property: JsonRequired] int Line);
}
