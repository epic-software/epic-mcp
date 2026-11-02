using System.Text.Json;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
public sealed class RecoveryTests
{
    /// <summary>
    /// Discards a successful response after commit, then reconciles in a fresh process.
    /// This does not simulate an uncertain SQLite commit or an external system.
    /// </summary>
    [Fact, Trait("Requirement", "finding-recovery")]
    public async Task Register_AfterCommittedResponseIsDiscarded_ReconcilesOneIdentityAfterRestart()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".db");
        var input = new { operationKey = "operation-29", title = "Title 31", description = "Description 43" };
        string committedId;
        await using (var first = await ServerProcess.StartAsync("findings", extra: new() { ["MCP_FINDINGS_DATABASE"] = path }))
        {
            using var discarded = await first.ActionAsync("findings.register", input);
            discarded.EnsureSuccessStatusCode();
            var rows = await first.ActionJsonAsync("findings.query", new { text = "Title 31" });
            committedId = Assert.Single(rows.EnumerateArray()).GetProperty("id").GetString()!;
        }
        await using var subject = await ServerProcess.StartAsync("findings", extra: new() { ["MCP_FINDINGS_DATABASE"] = path });

        var result = await subject.ActionJsonAsync("findings.register", input);

        Assert.Equal(committedId, result.GetProperty("id").GetString());
        Assert.Equal("operation-29", result.GetProperty("operationKey").GetString());
        Assert.Equal("Title 31", result.GetProperty("title").GetString());
        Assert.Equal("Description 43", result.GetProperty("description").GetString());
    }
}
