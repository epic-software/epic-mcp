using System.Reflection;
using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Server;

namespace Epic.UnitTests.ToolArgumentChecks;

/// <summary>
/// Verifies that a parameter marked with <see cref="KnownMembersOnlyAttribute"/> refuses a member that its type does not
/// have, at every depth, and that a parameter without the mark still lets binding drop it.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "mcp-argument-errors")]
public sealed class KnownMembersOnlyTests
{
    private static readonly MethodInfo s_method = ((Action<ProbeNote?, ProbeNote?>)Save).Method;
    private static readonly JsonElement s_schema = McpServerTool.Create(s_method, target: null).ProtocolTool.InputSchema;

    private static IReadOnlyList<string> Problems(string parameter, string note)
    {
        using var document = JsonDocument.Parse(note);
        return ToolArguments.Validate(s_schema, [KeyValuePair.Create(parameter, document.RootElement)], s_method);
    }

    /// <summary>
    /// An unknown member is named with its path and the members that come nearest, or with all of them when none does.
    /// </summary>
    /// <param name="note">The object.</param>
    /// <param name="expected">The one problem.</param>
    [Test]
    [Arguments("""{"titel":"x"}""", "'closed.titel' is not a member that this tool knows. Did you mean title?")]
    [Arguments("""{"Markdwon":"x"}""", "'closed.Markdwon' is not a member that this tool knows. Did you mean markdown?")]
    [Arguments("""{"part":{}}""", "'closed.part' is not a member that this tool knows. Did you mean parts?")]
    [Arguments("""{"xyz":"x"}""", "'closed.xyz' is not a member that this tool knows. The members there are: title, markdown, main, parts.")]
    [Arguments("""{"main":{"name":"x"}}""", "'closed.main.name' is not a member that this tool knows. The members there are: id, note.")]
    [Arguments("""{"parts":[{"id":"a"},{"note":"x","notes":"y"}]}""", "'closed.parts[1].notes' is not a member that this tool knows. Did you mean note?")]
    [Arguments("""{"main":{"dataNotice":"x"}}""", "'closed.main.dataNotice' is not a member that this tool knows. The members there are: id, note.")]
    public async Task Validate_AnUnknownMemberOfAMarkedParameter_IsRefusedWithTheNearestNames(string note, string expected)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems("closed", note);

        // Assert
        await Assert.That(string.Join(" ", actual)).IsEqualTo(expected);
    }

    /// <summary>
    /// Every member that the type has passes in any letter case, and so do the members that the mark lets go, at the top
    /// of the object. A parameter without the mark lets every unknown member go.
    /// </summary>
    /// <param name="parameter">The parameter that takes the object.</param>
    /// <param name="note">The object.</param>
    [Test]
    [Arguments("closed", """{"TITLE":"x","markdown":"y","Main":{"ID":"a","note":null},"parts":[]}""")]
    [Arguments("closed", """{"title":"x","dataNotice":"x","storage":"local"}""")]
    [Arguments("open", """{"titel":"x","main":{"name":"x"}}""")]
    public async Task Validate_MembersThatAreKnownOrIgnored_ReportsNoProblem(string parameter, string note)
    {
        // Arrange

        // Act
        IReadOnlyList<string> actual = Problems(parameter, note);

        // Assert
        await Assert.That(actual).IsEmpty();
    }

    private static void Save([KnownMembersOnly("dataNotice", "storage")] ProbeNote? closed = null, ProbeNote? open = null)
    {
    }

    /// <summary>
    /// An object with members at two depths and in a list.
    /// </summary>
    /// <param name="Title">Any text.</param>
    /// <param name="Markdown">Any text.</param>
    /// <param name="Main">One part.</param>
    /// <param name="Parts">More parts.</param>
    internal sealed record ProbeNote(string? Title = null, string? Markdown = null, ProbePart? Main = null, ProbePart[]? Parts = null);

    /// <summary>
    /// A part of the object.
    /// </summary>
    /// <param name="Id">Any text.</param>
    /// <param name="Note">Any text.</param>
    internal sealed record ProbePart(string? Id = null, string? Note = null);
}
