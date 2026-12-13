using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.ContractTests;

/// <summary>
/// Verifies over the wire that a whole number which the parameter of a tool cannot hold is refused before the tool
/// runs. An input schema says <c>integer</c> for a parameter of every width, so the boundary takes the width from
/// the method of the tool, also for a number inside an object or a list. Without that, such a number fails in
/// argument binding, and the caller gets an error that states no write outcome.
/// </summary>
[Property("Boundary", "Contract")]
[Property("Requirement", "mcp-argument-errors")]
[ParallelGroup("Tool boundary wire")]
public sealed class ToolBoundaryWholeNumberTests
{
    private static Task<WireFixture> Sut(ToolBoundaryTests.ProbeRuns runs) => WireFixture.StartAsync(new WidthModule(runs));

    /// <summary>
    /// A number outside what the parameter holds is answered with the range of the parameter and the outcome
    /// Rejected, as a number or as text. A range that the tool declares itself keeps its own answer.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="expected">The problem sentence the answer must hold.</param>
    [Test]
    [Arguments("""{"count":2147483648}""", "'count' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"count":-2147483649}""", "'count' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"count":"2147483648"}""", "'count' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"count":18446744073709551615}""", "'count' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"count":1,"cursor":9223372036854775808}""", "'cursor' must be between -9223372036854775808 and 9223372036854775807.")]
    [Arguments("""{"count":1,"small":256}""", "'small' must be between 0 and 255.")]
    [Arguments("""{"count":1,"small":-1}""", "'small' must be between 0 and 255.")]
    [Arguments("""{"count":1,"page":2147483648}""", "'page' must be between 1 and 100.")]
    [Arguments("""{"count":1,"range":{"start":2147483648}}""", "'range.start' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"count":1,"range":{"Start":2147483648}}""", "'range.start' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"count":1,"ranges":[{"start":1},{"start":2147483648}]}""", "'ranges[1].start' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"count":1,"ranges":[{"start":1},{"START":2147483648}]}""", "'ranges[1].start' must be between -2147483648 and 2147483647.")]
    [Arguments("""{"count":1,"positions":[1,2147483648]}""", "'positions[1]' must be between -2147483648 and 2147483647.")]
    public async Task CallToolAsync_WholeNumberThatTheParameterCannotHold_IsRejectedBeforeTheToolRuns(string arguments, string expected)
    {
        // Arrange
        var runs = new ToolBoundaryTests.ProbeRuns();
        await using WireFixture fixture = await Sut(runs);

        // Act
        CallToolResult actual = await fixture.Client.CallToolAsync("probe_numbers", Arguments(arguments));

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(Text(actual)).IsEqualTo($"Invalid arguments for 'probe_numbers'. {expected} Correct the arguments and call the tool again.");
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(runs.Count).IsEqualTo(0);
    }

    /// <summary>
    /// A number at either end of what the parameter holds reaches the tool unchanged, also one that only a wider
    /// parameter holds.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="count">The count the tool must receive.</param>
    /// <param name="cursor">The cursor the tool must receive.</param>
    [Test]
    [Arguments("""{"count":2147483647,"cursor":9223372036854775807,"small":255}""", int.MaxValue, long.MaxValue)]
    [Arguments("""{"count":-2147483648,"cursor":-9223372036854775808,"small":0}""", int.MinValue, long.MinValue)]
    [Arguments("""{"count":"2147483647","cursor":2147483648}""", int.MaxValue, 2147483648L)]
    [Arguments("""{"count":1,"cursor":2,"range":{"start":2147483647},"ranges":[{"start":1}],"positions":[-2147483648,7]}""", 1, 2L)]
    [Arguments("""{"count":1,"cursor":2,"range":{"Start":2147483647},"ranges":[{"START":1}]}""", 1, 2L)]
    public async Task CallToolAsync_WholeNumberThatTheParameterHolds_ReachesTheTool(string arguments, int count, long cursor)
    {
        // Arrange
        await using WireFixture fixture = await Sut(new ToolBoundaryTests.ProbeRuns());

        // Act
        CallToolResult actual = await fixture.Client.CallToolAsync("probe_numbers", Arguments(arguments));

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(Text(actual));
        JsonElement received = actual.StructuredContent!.Value;
        await Assert.That((received.GetProperty("count").GetInt32(), received.GetProperty("cursor").GetInt64())).IsEqualTo((count, cursor));
    }

    private static string Text(CallToolResult result) => string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    private static Dictionary<string, object?> Arguments(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().ToDictionary(property => property.Name, property => (object?)property.Value.Clone());
    }

    private sealed class WidthModule(ToolBoundaryTests.ProbeRuns runs) : IMcpModule
    {
        public string Id => "tool-boundary-numbers";
        public IReadOnlyCollection<McpFeature> Features => [];
        public IReadOnlyCollection<ModuleCapability> Capabilities => [];
        public void ConfigureServices(IServiceCollection services) => services.AddSingleton(runs);
        public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<WidthTools>();
        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    [McpServerToolType]
    internal sealed class WidthTools(ToolBoundaryTests.ProbeRuns runs)
    {
        [McpServerTool(Name = "probe_numbers", ReadOnly = true)]
        [Description("Echoes the whole numbers it received.")]
        public CallToolResult Numbers(int count, long? cursor = null, byte? small = null, [Range(1, 100)] int? page = null,
            LineSpan? range = null, LineSpan[]? ranges = null, int[]? positions = null)
        {
            runs.Add();
            return ToolResults.Ok(new { count, cursor, small, page, range, ranges, positions });
        }
    }

    internal sealed record LineSpan(int Start);
}
