using System.Text.Json;
using Epic.Mcp;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that broken tool arguments are answered with what to correct, and that acceptable ones pass.
/// </summary>
[Property("Requirement", "mcp-argument-errors")]
public sealed class ToolArgumentsTests
{
    private const string Id = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

    private const string Schema = """
        {
          "type": "object",
          "properties": {
            "workspaceId": { "type": "string", "format": "uuid" },
            "pageSize": { "type": ["integer", "null"], "default": null },
            "includeClosed": { "type": "boolean", "default": false },
            "verdict": { "type": "string", "enum": ["Accepted", "Dismissed"] },
            "note": { "type": ["string", "null"], "default": null },
            "request": {
              "type": ["object", "null"],
              "properties": {
                "title": { "type": "string" },
                "line": { "type": "integer" },
                "repositoryId": { "type": "string", "format": "uuid" },
                "embeds": { "$ref": "#/properties/request" }
              },
              "required": ["title"]
            },
            "paths": { "type": ["array", "null"], "items": { "type": "string" } }
          },
          "required": ["workspaceId", "verdict"]
        }
        """;

    private static IReadOnlyList<string> Sut(string schema, string? arguments)
    {
        using var parsedSchema = JsonDocument.Parse(schema);
        using JsonDocument? parsedArguments = arguments is null ? null : JsonDocument.Parse(arguments);
        return ToolArguments.Validate(parsedSchema.RootElement,
            parsedArguments?.RootElement.EnumerateObject().Select(property => new KeyValuePair<string, JsonElement>(property.Name, property.Value)));
    }

    /// <summary>
    /// Names the argument, what it must be and the kind of value received.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="expected">The problems in order, joined with a space.</param>
    [Test]
    [Arguments("""{}""", "'workspaceId' is required. 'verdict' is required.")]
    [Arguments("""{"workspaceId":"not-an-id","verdict":"Accepted"}""",
        "'workspaceId' must be a UUID string such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301; got a string that is not a UUID.")]
    [Arguments("""{"workspaceId":" 3f2504e0-4f89-41d3-9a0c-0305e82c3301 ","verdict":"Accepted"}""",
        "'workspaceId' must be a UUID string such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301; got a string that is not a UUID.")]
    [Arguments("""{"workspaceId":"3f2504e0-0x89-41d3-9a0c-0305e82c3301","verdict":"Accepted"}""",
        "'workspaceId' must be a UUID string such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301; got a string that is not a UUID.")]
    [Arguments("""{"workspaceId":"3f2504e0-+f89-41d3-9a0c-0305e82c3301","verdict":"Accepted"}""",
        "'workspaceId' must be a UUID string such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301; got a string that is not a UUID.")]
    [Arguments("""{"workspaceId":5,"verdict":"Accepted"}""",
        "'workspaceId' must be a UUID string such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301; got a number.")]
    [Arguments("""{"workspaceId":null,"verdict":"Accepted"}""",
        "'workspaceId' must be a UUID string such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301, not null.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":true}""", "'verdict' must be a string; got a boolean.")]
    [Arguments("""{"workspace_id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted"}""",
        "'workspaceId' is required. 'workspace_id' is not a parameter of this tool. Its parameters are: workspaceId, pageSize, includeClosed, verdict, note, request, paths.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","pageSize":"many"}""",
        "'pageSize' must be an integer; got a string that is not a number.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","pageSize":1.5}""",
        "'pageSize' must be an integer; got a number that is not whole.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","includeClosed":"yes"}""",
        "'includeClosed' must be true or false; got a string.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","includeClosed":null}""",
        "'includeClosed' must be true or false, not null.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","note":5}""", "'note' must be a string; got a number.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","request":"text"}""",
        "'request' must be an object; got a string.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","request":{"line":"x","repositoryId":null}}""",
        "'request.line' must be an integer; got a string that is not a number. " +
        "'request.repositoryId' must be a UUID string such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301, not null.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","request":{"embeds":5}}""",
        "'request.embeds' must be an object; got a number.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","request":{"embeds":{"embeds":{"line":"x"}}}}""",
        "'request.embeds.embeds.line' must be an integer; got a string that is not a number.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","paths":["a",1,{}]}""",
        "'paths[1]' must be a string; got a number. 'paths[2]' must be a string; got an object.")]
    public async Task Validate_BrokenArguments_NamesEachArgumentAndWhatItMustBe(string arguments, string expected)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Sut(Schema, arguments);

        // Assert
        await Assert.That(string.Join(" ", actual)).IsEqualTo(expected);
    }

    /// <summary>
    /// Accepts everything argument binding accepts, including what only the tool itself can judge.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    [Test]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted"}""")]
    [Arguments("""{"workspaceId":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","verdict":"dismissed"}""")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":" Dismissed "}""")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","pageSize":"25","includeClosed":true}""")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","pageSize":null,"note":null,"request":null,"paths":null}""")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","request":{"line":7,"unknownMember":true,"embeds":{"line":8},"title":null}}""")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"Accepted","request":{},"paths":[]}""")]
    public async Task Validate_ArgumentsBindingAccepts_ReportsNoProblem(string arguments)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Sut(Schema, arguments);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    private const string ConstraintSchema = """
        {
          "type": "object",
          "properties": {
            "scope": { "type": "string", "enum": ["thread", "project"], "default": "thread" },
            "comparison": { "type": ["string", "null"], "enum": ["Branch", "WorkingTree", null], "default": null },
            "pageSize": { "type": "integer", "minimum": 1, "maximum": 100, "default": 25 },
            "offset": { "type": "integer", "minimum": 0, "default": 0 },
            "ratio": { "type": ["number", "null"], "maximum": 1.5, "default": null },
            "request": { "type": "object", "properties": { "depth": { "type": "integer", "minimum": 1, "maximum": 3 } } }
          }
        }
        """;

    /// <summary>
    /// Holds a call to the values and ranges the tool declares, which binding alone does not enforce.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="expected">The problems in order, joined with a space.</param>
    [Test]
    [Arguments("""{"scope":"workspace"}""", "'scope' must be one of: thread, project.")]
    [Arguments("""{"comparison":""}""", "'comparison' must be one of: Branch, WorkingTree.")]
    [Arguments("""{"pageSize":0}""", "'pageSize' must be between 1 and 100.")]
    [Arguments("""{"pageSize":"101"}""", "'pageSize' must be between 1 and 100.")]
    [Arguments("""{"offset":-1}""", "'offset' must be at least 0.")]
    [Arguments("""{"ratio":2}""", "'ratio' must be at most 1.5.")]
    [Arguments("""{"request":{"depth":4}}""", "'request.depth' must be between 1 and 3.")]
    [Arguments("""{"scope":"workspace","pageSize":500}""", "'scope' must be one of: thread, project. 'pageSize' must be between 1 and 100.")]
    public async Task Validate_ValueOutsideTheDeclaredConstraint_NamesWhatIsAllowed(string arguments, string expected)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Sut(ConstraintSchema, arguments);

        // Assert
        await Assert.That(string.Join(" ", actual)).IsEqualTo(expected);
    }

    /// <summary>
    /// Takes an argument that lists names by one of those names only. Binding also reads a number, a number as text
    /// and a list of names as a member of an enumeration, and none of them is a name the tool lists: the member that a
    /// number selects follows the order of the members in the code, which no caller was told.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="expected">The problems in order, joined with a space.</param>
    [Test]
    [Arguments("""{"scope":0}""", "'scope' must be a string; got a number.")]
    [Arguments("""{"scope":1}""", "'scope' must be a string; got a number.")]
    [Arguments("""{"comparison":0}""", "'comparison' must be a string; got a number.")]
    [Arguments("""{"scope":"0"}""", "'scope' must be one of: thread, project.")]
    [Arguments("""{"scope":"1"}""", "'scope' must be one of: thread, project.")]
    [Arguments("""{"scope":" 0 "}""", "'scope' must be one of: thread, project.")]
    [Arguments("""{"scope":"-1"}""", "'scope' must be one of: thread, project.")]
    [Arguments("""{"comparison":"1"}""", "'comparison' must be one of: Branch, WorkingTree.")]
    [Arguments("""{"scope":"thread, project"}""", "'scope' must be one of: thread, project.")]
    [Arguments("""{"scope":"thread,thread"}""", "'scope' must be one of: thread, project.")]
    public async Task Validate_NumberOrListForAnArgumentThatListsNames_NamesWhatIsAllowed(string arguments, string expected)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Sut(ConstraintSchema, arguments);

        // Assert
        await Assert.That(string.Join(" ", actual)).IsEqualTo(expected);
    }

    /// <summary>
    /// Passes every value inside the declared constraints, read as leniently as binding reads it.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    [Test]
    [Arguments("""{"scope":"project","comparison":"Branch","pageSize":1,"offset":0,"ratio":1.5}""")]
    [Arguments("""{"scope":" Project ","comparison":"workingtree","pageSize":"100","ratio":null}""")]
    [Arguments("""{"scope":"THREAD","comparison":null,"pageSize":100,"offset":2147483647,"ratio":-3}""")]
    [Arguments("""{"scope":"thread","request":{"depth":3}}""")]
    public async Task Validate_ValueInsideTheDeclaredConstraint_ReportsNoProblem(string arguments)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Sut(ConstraintSchema, arguments);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// Tells a caller that a tool without parameters takes no arguments.
    /// </summary>
    [Test]
    public async Task Validate_ArgumentForToolWithoutParameters_SaysTheToolTakesNone()
    {
        // Arrange
        const string schema = """{"type":"object","properties":{}}""";

        // Act
        IReadOnlyList<string> actual = Sut(schema, """{"extra":1}""");

        // Assert
        await Assert.That(await Assert.That(actual).HasSingleItem()).IsEqualTo("'extra' is not a parameter of this tool; it takes no arguments.");
    }

    /// <summary>
    /// Treats a call without an argument object as a call with no arguments.
    /// </summary>
    [Test]
    public async Task Validate_NoArgumentObject_ReportsTheRequiredArguments()
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Sut(Schema, null);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "'workspaceId' is required.", "'verdict' is required." }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Keeps a value out of the answer, because an argument can hold a secret.
    /// </summary>
    [Test]
    public async Task Validate_RejectedValue_IsNotRepeatedInTheProblem()
    {
        // Arrange
        const string arguments = """{"workspaceId":"secret-token-value","verdict":{"value":"secret-verdict"},"surprise":"secret-extra"}""";

        // Act
        IReadOnlyList<string> actual = Sut(Schema, arguments);

        // Assert
        await Assert.That(actual.Count).IsEqualTo(3);
        await Assert.That(string.Join(" ", actual)).DoesNotContain("secret-");
    }

    /// <summary>
    /// Limits one answer to eight problems.
    /// </summary>
    [Test]
    public async Task Validate_ManyProblems_ReportsTheFirstEight()
    {
        // Arrange
        string arguments = "{" + string.Join(",", Enumerable.Range(0, 12).Select(index => $"\"unknown{index}\":1")) + "}";

        // Act
        IReadOnlyList<string> actual = Sut(Schema, arguments);

        // Assert
        await Assert.That(actual.Count).IsEqualTo(8);
        await Assert.That(actual[0]).IsEqualTo("'workspaceId' is required.");
    }

    /// <summary>
    /// Passes a call whose schema the check cannot read, leaving the judgment to argument binding.
    /// </summary>
    /// <param name="schema">An input schema without checkable parts.</param>
    [Test]
    [Arguments("true")]
    [Arguments("""{"type":"object"}""")]
    [Arguments("""{"type":"object","properties":{"value":{"anyOf":[{"type":"string"},{"type":"integer"}]},"other":true}}""")]
    public async Task Validate_SchemaWithoutCheckableParts_ReportsNoProblem(string schema)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Sut(schema, """{"value":{"nested":[1]},"other":null}""");

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// Uses the example identifier the messages show.
    /// </summary>
    [Test]
    public async Task Validate_ExampleIdentifierFromTheMessage_IsAccepted()
    {
        // Arrange
        string arguments = $$"""{"workspaceId":"{{Id}}","verdict":"Accepted"}""";

        // Act
        IReadOnlyList<string> actual = Sut(Schema, arguments);

        // Assert
        await Assert.That(actual).IsEmpty();
    }
}
