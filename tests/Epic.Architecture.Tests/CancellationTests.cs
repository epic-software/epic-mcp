using System.Text.Json.Nodes;
using Epic.Mcp;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class CancellationTests
{
    [Fact, Trait("Requirement", "cancellation")]
    public async Task SendCancellation_ActiveRequest_CancelsWorkAndLeavesHostReady()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", ServerProcess.FixtureRoot,
            new() { ["EPIC_FIXTURE_CANCELLATION_FILE"] = path });
        JsonRpcRequest request = WaitingRequest();
        Task<JsonRpcResponse> pending = server.Client.SendRequestAsync(request);
        Assert.Equal(new[] { "started" }, await FileEvidence.WaitForLinesAsync(path, 1));

        await server.Client.SendNotificationAsync(NotificationMethods.CancelledNotification,
            new CancelledNotificationParams { RequestId = request.Id }, ModuleContract.Json);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(new[] { "started", "cancelled" }, await FileEvidence.WaitForLinesAsync(path, 2));
        Assert.True((await server.ProbeAsync()).GetProperty("ready").GetBoolean());
    }

    [Fact, Trait("Requirement", "shutdown")]
    public async Task StopAsync_ActiveRequest_CancelsWorkBeforeExit()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", ServerProcess.FixtureRoot,
            new() { ["EPIC_FIXTURE_CANCELLATION_FILE"] = path });
        Task<JsonRpcResponse> pending = server.Client.SendRequestAsync(WaitingRequest());
        Assert.Equal(new[] { "started" }, await FileEvidence.WaitForLinesAsync(path, 1));

        await server.StopAsync();

        Exception? error = await Record.ExceptionAsync(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.NotNull(error);
        Assert.Equal(new[] { "started", "cancelled" }, await FileEvidence.WaitForLinesAsync(path, 2));
        Assert.Equal(0, server.ExitCode);
    }

    [Fact, Trait("Requirement", "shutdown")]
    public async Task StopAsync_SelectedServices_DisposesEachServiceOnce()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("index,reviews,workspace-catalog", ServerProcess.FixtureRoot,
            new() { ["EPIC_FIXTURE_DISPOSAL_FILE"] = path });

        await server.StopAsync();

        Assert.Equal(new[] { "index", "reviews" }, (await FileEvidence.WaitForLinesAsync(path, 2)).Order(StringComparer.Ordinal));
        Assert.Equal(0, server.ExitCode);
    }

    [Fact, Trait("Requirement", "shutdown")]
    public async Task StopAsync_IdleHost_PreservesProcessCompletionDetails()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("");

        await server.StopAsync();

        StdioClientCompletionDetails completion = Assert.IsType<ModelContextProtocol.Client.StdioClientCompletionDetails>(await server.Client.Completion);
        Assert.Equal(0, completion.ExitCode);
        Assert.Equal(0, server.ExitCode);
    }

    private static JsonRpcRequest WaitingRequest() => new()
    {
        Id = new RequestId("cancel-probe-17"),
        Method = RequestMethods.ToolsCall,
        Params = new JsonObject { ["name"] = "findings_wait" }
    };
}
