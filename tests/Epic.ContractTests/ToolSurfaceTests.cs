using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// MCPEXP003: one probe tool declares app visibility through the experimental MCP Apps API, as the production tools do.
#pragma warning disable MCPEXP003

namespace Epic.ContractTests;

/// <summary>
/// Verifies what the surface check reports, and that a tool that declares its whole surface passes it.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ToolSurfaceTests
{
    private static ProbeModule Complete => new(server => server.WithTools<SurfaceNoteTools>(), SurfaceNoteTools.ReadName);

    private static ProbeModule Bare => new(server => server.WithTools<SurfaceBareTools>().WithMcpApps(), "surface_bare", "surface_app_only");

    /// <summary>
    /// A tool that declares its whole surface by the shared recipe has nothing to report.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_ToolWrittenByTheRecipe_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        ProbeModule module = Complete;

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    /// <summary>
    /// Each part of the surface a tool leaves out is named, so one run tells a module owner everything to add.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_ToolThatDeclaresOnlyItsName_NamesEachMissingPart(CancellationToken cancellationToken)
    {
        // Arrange
        ProbeModule module = Bare;

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual.Where(problem => problem.StartsWith("surface_bare:", StringComparison.Ordinal))).IsEquivalentTo(new[]
        {
            "surface_bare: no title.",
            "surface_bare: no description.",
            "surface_bare: parameter 'text' has no description.",
            "surface_bare: parameter 'request' has no description.",
            "surface_bare: parameter 'request.title' has no description.",
            "surface_bare: parameter 'request.items' has no description.",
            "surface_bare: parameter 'request.items[].name' has no description.",
            "surface_bare: readOnlyHint is not set.",
            "surface_bare: destructiveHint is not set.",
            "surface_bare: openWorldHint is not set.",
            "surface_bare: no output schema."
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A tool declared for the app view alone is checked too, although a client without the app view never lists it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_ToolForTheAppViewAlone_IsChecked(CancellationToken cancellationToken)
    {
        // Arrange
        ProbeModule module = Bare;

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).Contains("surface_app_only: no title.");
    }

    /// <summary>
    /// A difference between the tools a module declares and the tools it lists is a problem, so the check cannot
    /// pass over a listing that misses a tool.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ProblemsAsync_DeclaredToolsDifferFromListedTools_NamesBothSides(CancellationToken cancellationToken)
    {
        // Arrange
        var module = new ProbeModule(server => server.WithTools<SurfaceNoteTools>(), "surface_missing");

        // Act
        IReadOnlyList<string> actual = await ToolSurface.ProblemsAsync(module, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[]
        {
            "surface_missing: declared by the module but not listed.",
            "surface_note_read: listed but not declared by the module."
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The recipe reaches the listing: the title, the texts, the values an enumeration and a text parameter
    /// accept, the bounds of a number and the description of a result member.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ListAsync_ToolWrittenByTheRecipe_DeclaresDescriptionsChoicesAndBounds(CancellationToken cancellationToken)
    {
        // Arrange
        ProbeModule module = Complete;

        // Act
        IReadOnlyList<Tool> actual = await ToolSurface.ListAsync(module, cancellationToken: cancellationToken);

        // Assert
        Tool tool = actual.Single();
        JsonElement parameters = tool.InputSchema.GetProperty("properties");
        await Assert.That(tool.Title).IsEqualTo("Read a note");
        await Assert.That(tool.Description).IsEqualTo("Reads one part of a stored note.");
        await Assert.That(parameters.GetProperty("noteId").GetProperty("description").GetString()).IsEqualTo("ID of the note to read.");
        await Assert.That(parameters.GetProperty("section").GetProperty("enum").GetRawText()).IsEqualTo("""["body","summary"]""");
        await Assert.That(parameters.GetProperty("format").GetProperty("enum").GetRawText()).IsEqualTo("""["plain","markdown"]""");
        await Assert.That(parameters.GetProperty("limit").GetProperty("minimum").GetInt32()).IsEqualTo(1);
        await Assert.That(parameters.GetProperty("limit").GetProperty("maximum").GetInt32()).IsEqualTo(TextWindow.MaxLimit);
        await Assert.That(parameters.GetProperty("limit").GetProperty("description").GetString()).IsEqualTo(TextWindow.LimitDescription);
        await Assert.That(tool.OutputSchema!.Value.GetProperty("properties").GetProperty("text").GetProperty("description").GetString())
            .IsEqualTo("Text of this part of the note.");
    }

    /// <summary>
    /// A result built from the declared record has the shape the output schema promises, the shared text window included.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ResultProblems_ResultOfTheDeclaredRecord_ReportsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        Tool tool = (await ToolSurface.ListAsync(Complete, cancellationToken: cancellationToken)).Single();
        CallToolResult result = SurfaceNoteTools.Read(Guid.NewGuid(), SurfaceSection.Summary, limit: 4);

        // Act
        IReadOnlyList<string> actual = ToolSurface.ResultProblems(tool, result);

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That(result.StructuredContent!.Value.GetProperty("window").GetProperty("nextOffset").GetInt32()).IsEqualTo(4);
    }

    /// <summary>
    /// A result that leaves the declared shape is reported by place: a missing member, an enumeration sent as a
    /// number, a wrong type inside a nested object and a member the schema does not declare.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ResultProblems_ResultOutsideTheDeclaredShape_NamesEachPlace(CancellationToken cancellationToken)
    {
        // Arrange
        Tool tool = (await ToolSurface.ListAsync(Complete, cancellationToken: cancellationToken)).Single();
        CallToolResult result = ToolResults.Ok(new { section = 1, window = new { offset = "0", length = 0, totalLength = 0 }, extra = true });

        // Act
        IReadOnlyList<string> actual = ToolSurface.ResultProblems(tool, result);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[]
        {
            "$.text: is required but missing.",
            "$.section: must be string, but is a number.",
            "$.window.offset: must be integer, but is a string.",
            "$.extra: is not declared in the output schema."
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// An error result is not a result of the declared shape, so it never passes the check by accident.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task ResultProblems_ErrorResult_IsReported(CancellationToken cancellationToken)
    {
        // Arrange
        Tool tool = (await ToolSurface.ListAsync(Complete, cancellationToken: cancellationToken)).Single();

        // Act
        IReadOnlyList<string> actual = ToolSurface.ResultProblems(tool, ToolResults.Error(ModuleFailure.NotFound, "The note does not exist."));

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "surface_note_read: the result is an error." }, CollectionOrdering.Matching);
    }

    private sealed class ProbeModule(Action<IMcpServerBuilder> register, params string[] tools) : IMcpModule
    {
        public string Id => "tool-surface";
        public IReadOnlyCollection<McpFeature> Features => [.. tools.Select(name => new McpFeature("tool", name))];
        public IReadOnlyCollection<ModuleCapability> Capabilities => [];
        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void ConfigureMcp(IMcpServerBuilder server) => register(server);
        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}

/// <summary>
/// Names the parts of a probe note; the wire names are lower case, as a caller writes them.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<SurfaceSection>))]
internal enum SurfaceSection
{
    /// <summary>
    /// The whole text of the note.
    /// </summary>
    [JsonStringEnumMemberName("body")]
    Body,

    /// <summary>
    /// The short version of the note.
    /// </summary>
    [JsonStringEnumMemberName("summary")]
    Summary
}

/// <summary>
/// Declares the result of the probe note tool, with a description on every member a caller reads.
/// </summary>
internal sealed record SurfaceNote(
    [property: Description("Part of the note that was read.")] SurfaceSection Section,
    [property: Description("Text of this part of the note.")] string Text,
    [property: Description("Position of the returned text in the whole text.")] TextWindow Window);

/// <summary>
/// Carries an object argument of the probe note tool, with a description on every member a caller writes.
/// </summary>
internal sealed record SurfaceMarks(
    [property: Description("Words to mark.")] IReadOnlyList<string> Words,
    [Description("True to match the letter case of a word.")] bool MatchCase = false);

/// <summary>
/// Shows one tool that declares its whole surface: a title, explicit annotations, a description on the tool and
/// on every parameter, constrained parameters and a declared result record.
/// </summary>
/// <remarks>
/// The parameter texts are attributes here. A tool in <c>src</c> writes them as <c>param</c> documentation on a
/// <c>partial</c> method instead; the MCP SDK generator copies those only in a project that writes a
/// documentation file, which a test project does not.
/// </remarks>
[McpServerToolType]
internal sealed class SurfaceNoteTools
{
    internal const string ReadName = "surface_note_read";

    private const string Note = "First line.\nSecond line.\n";

    /// <summary>
    /// Reads a fixed note so the listing and the result can be checked without storage.
    /// </summary>
    [McpServerTool(Name = ReadName, Title = "Read a note", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(SurfaceNote))]
    [Description("Reads one part of a stored note.")]
    public static CallToolResult Read([Description("ID of the note to read.")] Guid noteId,
        [Description("Part of the note to read.")] SurfaceSection section = SurfaceSection.Body,
        [Description("Form the text is returned in.")][AllowedValues("plain", "markdown")] string format = "plain",
        [Description("Words to mark in the text; leave out to mark nothing.")] SurfaceMarks? marks = null,
        [Description(TextWindow.OffsetDescription)][Range(0, int.MaxValue)] int offset = 0,
        [Description(TextWindow.LimitDescription)][Range(1, TextWindow.MaxLimit)] int limit = TextWindow.DefaultLimit)
    {
        // The probe reads the same note whatever it is asked for.
        _ = (noteId, format, marks);
        var window = TextWindow.Read(Note, offset, limit);
        return ToolResults.Ok(new SurfaceNote(section, window.Text, window));
    }
}

/// <summary>
/// Carries an object argument whose members have no text for a caller.
/// </summary>
internal sealed record SurfaceBareRequest(string Title, IReadOnlyList<SurfaceBareItem>? Items = null);

/// <summary>
/// Carries a member of a list inside an object argument.
/// </summary>
internal sealed record SurfaceBareItem(string Name);

/// <summary>
/// Holds tools that declare nothing but a name, to show what the surface check reports.
/// </summary>
[McpServerToolType]
internal sealed class SurfaceBareTools
{
    [McpServerTool(Name = "surface_bare")]
    public static CallToolResult Bare(string text, SurfaceBareRequest? request = null) => ToolResults.Ok(new { text, request });

    [McpServerTool(Name = "surface_app_only")]
    [McpAppUi(ResourceUri = "ui://probe/surface.html", Visibility = [McpUiToolVisibility.App])]
    public static CallToolResult AppOnly() => ToolResults.Ok(new { ran = true });
}
