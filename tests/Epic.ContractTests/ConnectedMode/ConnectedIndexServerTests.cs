namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Checks the server that the tests of connected mode start: a start that does not succeed leaves nothing open, so a
/// test that is cancelled or fails on its way costs the tests after it no connection and no thread.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexServerTests
{
    [Test]
    public async Task StartAsync_Cancelled_ReleasesTheNetworkItWasGiven()
    {
        // Arrange
        var remote = new WatchedNetwork();

        // Act
        Func<Task> act = () => ConnectedIndexServer.StartAsync(remote, new CancellationToken(canceled: true));

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(remote.IsReleased).IsTrue();
    }

    private sealed class WatchedNetwork : HttpMessageHandler
    {
        internal bool IsReleased { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A server that does not start sends nothing.");

        protected override void Dispose(bool disposing)
        {
            IsReleased = true;
            base.Dispose(disposing);
        }
    }
}
