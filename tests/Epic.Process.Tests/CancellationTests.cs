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
    public async Task SendCancellation_ActiveRequest_CancelsWorkAndLeavesHostReady(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut,
            new() { ["EPIC_FIXTURE_CANCELLATION_FILE"] = path }, cancellationToken: cancellationToken);
        JsonRpcRequest request = WaitingRequest();
        Task<JsonRpcResponse> pending = server.Client.SendRequestAsync(request, cancellationToken: CancellationToken.None);

        // Act
        var actual = await FileEvidence.WaitForLinesAsync(path, 1, cancellationToken);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "started" }, CollectionOrdering.Matching);

        await server.Client.SendNotificationAsync(NotificationMethods.CancelledNotification,
            new CancelledNotificationParams { RequestId = request.Id }, ModuleContract.Json, cancellationToken);

        await Task.WhenAny(pending).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await Assert.That(() => pending).Throws<OperationCanceledException>();
        await Assert.That(await FileEvidence.WaitForLinesAsync(path, 2, cancellationToken)).IsEquivalentTo(new[] { "started", "cancelled" }, CollectionOrdering.Matching);
        await Assert.That((await server.ProbeAsync()).GetProperty("ready").GetBoolean()).IsTrue();
    }

    [Test, Property("Requirement", "shutdown")]
    public async Task StopAsync_ActiveRequest_CancelsWorkBeforeExit(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut,
            new() { ["EPIC_FIXTURE_CANCELLATION_FILE"] = path }, cancellationToken: cancellationToken);
        // Keep the request independent of the test watchdog so host shutdown has to settle it.
        Task<JsonRpcResponse> pending = server.Client.SendRequestAsync(WaitingRequest(), cancellationToken: CancellationToken.None);

        // Act
        var actual = await FileEvidence.WaitForLinesAsync(path, 1, cancellationToken);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "started" }, CollectionOrdering.Matching);

        await server.StopAsync(cancellationToken);

        // The watchdog bounds settlement, and only the request itself can satisfy the failure assertion.
        await Task.WhenAny(pending).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        // The SDK settles the request through cancellation or a clean stdio close, depending on which it observes first.
        if (pending.IsCanceled)
        {
            await Assert.That(() => pending).ThrowsExactly<TaskCanceledException>();
        }
        else
        {
            ClientTransportClosedException closed = (await Assert.That(() => pending).ThrowsExactly<ClientTransportClosedException>())!;
            StdioClientCompletionDetails details = (await Assert.That(closed.Details).IsTypeOf<StdioClientCompletionDetails>())!;
            await Assert.That(details.ExitCode).IsEqualTo(0);
        }

        await Assert.That(await FileEvidence.WaitForLinesAsync(path, 2, cancellationToken)).IsEquivalentTo(new[] { "started", "cancelled" }, CollectionOrdering.Matching);
        await Assert.That(server.ExitCode).IsEqualTo(0);
    }

    [Test, Property("Requirement", "shutdown")]
    public async Task StopAsync_SelectedServices_DisposesEachServiceOnce(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".txt");
        await using ServerProcess server = await ServerProcess.StartAsync("index,reviews,workspace-catalog", Sut,
            new() { ["EPIC_FIXTURE_DISPOSAL_FILE"] = path }, cancellationToken: cancellationToken);

        await server.StopAsync(cancellationToken);

        // Act
        IOrderedEnumerable<string> actual = (await FileEvidence.WaitForLinesAsync(path, 2, cancellationToken)).Order(StringComparer.Ordinal);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "index", "reviews" }, CollectionOrdering.Matching);
        await Assert.That(server.ExitCode).IsEqualTo(0);
    }

    [Test, Property("Requirement", "shutdown")]
    public async Task StopAsync_IdleHost_PreservesProcessCompletionDetails(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("", cancellationToken: cancellationToken);

        await server.StopAsync(cancellationToken);

        // Act
        ClientCompletionDetails actual = await server.Client.Completion.WaitAsync(cancellationToken);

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
