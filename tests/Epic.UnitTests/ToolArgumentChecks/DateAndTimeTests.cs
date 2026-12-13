using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Epic.UnitTests.ToolArgumentChecks;

/// <summary>
/// Verifies that a date, and a date and time, which binding cannot read are refused with the form that is meant, and
/// that the check reads them as binding does.
/// </summary>
/// <remarks>
/// The schema and the types come from the method of a tool, as the server generates and passes them.
/// </remarks>
[Property("Boundary", "Unit")]
[Property("Requirement", "mcp-argument-errors")]
public sealed class DateAndTimeTests
{
    private const string Time = "must be a date and time with an offset such as 2026-12-01T09:30:00+01:00";
    private const string NoTime = "got a string that is not a date and time with an offset.";
    private const string Day = "must be a date such as 2026-12-01";
    private static readonly MethodInfo s_method = ((Action<ProbeSource>)Save).Method;
    private static readonly JsonElement s_schema = McpServerTool.Create(s_method, target: null).ProtocolTool.InputSchema;

    private static IReadOnlyList<string> Problems(string source)
    {
        using var document = JsonDocument.Parse(source);
        return ToolArguments.Validate(s_schema, [KeyValuePair.Create("source", document.RootElement)], s_method);
    }

    /// <summary>
    /// What binding cannot read as a date or as a date and time is refused by the name of the member and the form that
    /// is meant. A null is refused where the member takes none. A date and time without an offset is refused although
    /// binding reads it, because it would be read in the time zone of the PC.
    /// </summary>
    /// <param name="source">The nested object.</param>
    /// <param name="expected">What is told about the member.</param>
    [Test]
    [Arguments("""{"retrievedAt":null}""", "'source.retrievedAt' " + Time + ", not null.")]
    [Arguments("""{"retrievedAt":""}""", "'source.retrievedAt' " + Time + "; " + NoTime)]
    [Arguments("""{"retrievedAt":"yesterday"}""", "'source.retrievedAt' " + Time + "; " + NoTime)]
    [Arguments("""{"retrievedAt":"01-12-2026 09:30"}""", "'source.retrievedAt' " + Time + "; " + NoTime)]
    [Arguments("""{"retrievedAt":"2026-13-01T00:00:00Z"}""", "'source.retrievedAt' " + Time + "; " + NoTime)]
    [Arguments("""{"retrievedAt":"2026-12-01T09:30:00"}""", "'source.retrievedAt' " + Time + "; " + NoTime)]
    [Arguments("""{"retrievedAt":"2026-12-01"}""", "'source.retrievedAt' " + Time + "; " + NoTime)]
    [Arguments("""{"RetrievedAt":1764577800}""", "'source.retrievedAt' " + Time + "; got a number.")]
    [Arguments("""{"retrievedAt":"2026-12-01T09:30:00Z","checkedAt":"2026-12-01T09:30:00"}""", "'source.checkedAt' " + Time + "; " + NoTime)]
    [Arguments("""{"retrievedAt":"2026-12-01T09:30:00Z","publishedOn":"December 2026"}""", "'source.publishedOn' " + Day + "; got a string that is not a date.")]
    [Arguments("""{"retrievedAt":"2026-12-01T09:30:00Z","publishedOn":"2026-12-01T00:00:00Z"}""", "'source.publishedOn' " + Day + "; got a string that is not a date.")]
    public async Task Validate_ATimeOrADateThatBindingCannotRead_NamesTheMemberAndTheForm(string source, string expected)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems(source);

        // Assert
        await Assert.That(string.Join(" ", actual)).IsEqualTo(expected);
    }

    /// <summary>
    /// A date and time with an offset and a date pass, and so does null for a member that takes it. Binding reads the
    /// same text here, so the check is not stricter than it.
    /// </summary>
    /// <param name="source">The nested object.</param>
    [Test]
    [Arguments("""{"retrievedAt":"2026-12-01T09:30:00Z"}""")]
    [Arguments("""{"retrievedAt":"2026-12-01T10:30:00+01:00","publishedOn":"2026-11-30","checkedAt":"2026-12-01T09:30:00.123-05:00"}""")]
    [Arguments("""{"retrievedAt":"2026-12-01T09:30Z","publishedOn":null,"checkedAt":null}""")]
    [Arguments("""{"retrievedAt":"2026-12-01T09:30:00+00:00"}""")]
    public async Task Validate_ATimeWithAnOffsetAndADate_ReportsNoProblem(string source)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems(source);
        ProbeSource? bound = JsonSerializer.Deserialize<ProbeSource>(source, McpJsonUtilities.DefaultOptions);

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That(bound!.RetrievedAt.UtcDateTime).IsEqualTo(new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc));
    }

    private static void Save(ProbeSource source)
    {
    }

    /// <summary>
    /// A source with the kinds of date that a tool of Epic takes.
    /// </summary>
    /// <param name="RetrievedAt">A time that must be given.</param>
    /// <param name="PublishedOn">A date, or null.</param>
    /// <param name="CheckedAt">A time, or null.</param>
    internal sealed record ProbeSource([property: JsonRequired] DateTimeOffset RetrievedAt, DateOnly? PublishedOn = null, DateTimeOffset? CheckedAt = null);
}
