using Epic.Mcp.Host;
using Epic.Mcp.Hosting;

namespace Epic.UnitTests;

/// <summary>
/// Verifies the bounded diagnostic the host can print before logging is configured.
/// </summary>
[Property("Requirement", "failure-tracing-startup")]
public sealed class StartupFailureTests
{
    [Test]
    [Arguments(1)]
    [Arguments(3)]
    [Arguments(9)]
    public async Task Format_ReportsEachInnerCauseWithinTheDepthLimit(int depth)
    {
        Exception cause = new ArgumentException("bad configuration");
        for (int i = 1; i < depth; i++)
        {
            cause = new InvalidOperationException($"layer {i}", cause);
        }

        string[] lines = StartupFailure.Format(new ModuleException("MOD020", "Registration failed for 'workspace'.", cause))
            .Split(Environment.NewLine);

        await Assert.That(lines[0]).IsEqualTo("MOD020: Registration failed for 'workspace'.");
        await Assert.That(lines.Length).IsEqualTo(1 + Math.Min(depth, 8));
        await Assert.That(lines[^1].EndsWith("...", StringComparison.Ordinal)).IsEqualTo(depth > 8);
        await Assert.That(lines.Skip(1).All(line => line.StartsWith("  caused by ", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task Format_HostCompositionFailure_UsesOnlyTheFirstBoundedMessageLine()
    {
        var empty = new ArgumentException("");
        var longMessage = new InvalidOperationException(new string('x', 600) + "\r\nprivate line", empty);
        string[] lines = StartupFailure.Format(new InvalidOperationException("outer details", longMessage)).Split(Environment.NewLine);

        await Assert.That(lines[0]).IsEqualTo("MOD020: Host composition failed (InvalidOperationException).");
        await Assert.That(lines[1].Length).IsEqualTo(500);
        await Assert.That(lines[1]).EndsWith("...");
        await Assert.That(lines[2]).IsEqualTo("  caused by ArgumentException.");
    }

    [Test]
    public async Task Format_MasksConfiguredTokensInTheOuterMessageAndInnerCause()
    {
        var variables = new Dictionary<string, string>
        {
            ["EPIC_GITHUB_TOKEN"] = "fixture-secret",
            ["EPIC_ADO_PAT"] = "fixture-secret-ado",
            ["MCP_UI_TOKEN"] = "fixture-secret-ui"
        };
        var cause = new ArgumentException($"Refused credentials {variables["EPIC_ADO_PAT"]} and {variables["MCP_UI_TOKEN"]}.");
        var error = new ModuleException("MOD020", $"Rejected credential {variables["EPIC_GITHUB_TOKEN"]}.", cause);

        string[] lines = StartupFailure.Format(error, name => variables.GetValueOrDefault(name)).Split(Environment.NewLine);

        await Assert.That(lines[0]).IsEqualTo("MOD020: Rejected credential ***.");
        await Assert.That(lines[1]).IsEqualTo("  caused by ArgumentException: Refused credentials *** and ***.");
    }
}
