using System.Text.Json.Nodes;
using Epic.Mcp;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Boundary", "Process")]
[ParallelGroup("Published hosts")]
public sealed class CancellationTests
{
    private static string Sut => ServerProcess.FixtureRoot;

    [Test, Property("Requirement", "cancellation")]
    public async Task SendCancellation_ActiveRequest_CancelsWorkAndLeavesHostReady()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut,
            new() { ["EPIC_FIXTURE_CANCELLATION_FILE"] = path });
        JsonRpcRequest request = WaitingRequest();
        Task<JsonRpcResponse> pending = server.Client.SendRequestAsync(request);

        // Act
        var actual = await FileEvidence.WaitForLinesAsync(path, 1);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "started" }, CollectionOrdering.Matching);

        await server.Client.SendNotificationAsync(NotificationMethods.CancelledNotification,
            new CancelledNotificationParams { RequestId = request.Id }, ModuleContract.Json);

        await Assert.That(() => pending.WaitAsync(TimeSpan.FromSeconds(10))).Throws<OperationCanceledException>();
        await Assert.That(await FileEvidence.WaitForLinesAsync(path, 2)).IsEquivalentTo(new[] { "started", "cancelled" }, CollectionOrdering.Matching);
        await Assert.That((await server.ProbeAsync()).GetProperty("ready").GetBoolean()).IsTrue();
    }

    [Test, Property("Requirement", "shutdown")]
    public async Task StopAsync_ActiveRequest_CancelsWorkBeforeExit(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut,
            new() { ["EPIC_FIXTURE_CANCELLATION_FILE"] = path });
        // Keep the request independent of the test watchdog so host shutdown has to settle it.
        Task<JsonRpcResponse> pending = server.Client.SendRequestAsync(WaitingRequest(), cancellationToken: CancellationToken.None);

        // Act
        var actual = await FileEvidence.WaitForLinesAsync(path, 1);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "started" }, CollectionOrdering.Matching);

        await server.StopAsync();

        // The watchdog bounds settlement, and only the request itself can satisfy the failure assertion.
        await Task.WhenAny(pending).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await Assert.That(() => pending).Throws<Exception>();
        await Assert.That(await FileEvidence.WaitForLinesAsync(path, 2)).IsEquivalentTo(new[] { "started", "cancelled" }, CollectionOrdering.Matching);
        await Assert.That(server.ExitCode).IsEqualTo(0);
    }

    [Test, Property("Requirement", "shutdown")]
    public async Task StopAsync_SelectedServices_DisposesEachServiceOnce()
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("index,reviews,workspace-catalog", Sut,
            new() { ["EPIC_FIXTURE_DISPOSAL_FILE"] = path });

        await server.StopAsync();

        // Act
        IOrderedEnumerable<string> actual = (await FileEvidence.WaitForLinesAsync(path, 2)).Order(StringComparer.Ordinal);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "index", "reviews" }, CollectionOrdering.Matching);
        await Assert.That(server.ExitCode).IsEqualTo(0);
    }

    [Test, Property("Requirement", "shutdown")]
    public async Task StopAsync_IdleHost_PreservesProcessCompletionDetails()
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("");

        await server.StopAsync();

        // Act
        ClientCompletionDetails actual = await server.Client.Completion;

        // Assert
        StdioClientCompletionDetails completion = (await Assert.That(actual).IsTypeOf<ModelContextProtocol.Client.StdioClientCompletionDetails>())!;
        await Assert.That(completion.ExitCode).IsEqualTo(0);
        await Assert.That(server.ExitCode).IsEqualTo(0);
    }

    private static JsonRpcRequest WaitingRequest() => new()
    {
        Id = new RequestId("cancel-probe-17"),
        Method = RequestMethods.ToolsCall,
        Params = new JsonObject { ["name"] = "findings_wait" }
    };
}
