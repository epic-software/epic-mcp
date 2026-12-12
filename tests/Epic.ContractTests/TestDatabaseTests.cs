using Epic.Testing;

namespace Epic.ContractTests;

/// <summary>
/// Pins cancellation and recovery of the shared SQLite test template.
/// </summary>
public sealed class TestDatabaseTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("epic-test-template-");

    /// <summary>
    /// A canceled caller must leave a cold template and its destination untouched.
    /// </summary>
    [Test]
    public async Task CopyAsync_PreCanceled_DoesNotStartTemplateOrCreateDirectory()
    {
        int builds = 0;
        var template = new TestDatabase.Template(() =>
        {
            builds++;
            return Task.FromResult(new byte[] { 1 });
        });
        string destination = Path.Combine(_directory.FullName, "new", "epic.db");

        await Assert.That(() => template.CopyAsync(destination, new CancellationToken(canceled: true)))
            .Throws<OperationCanceledException>();

        await Assert.That(builds).IsEqualTo(0);
        await Assert.That(Directory.Exists(Path.GetDirectoryName(destination))).IsFalse();
    }

    /// <summary>
    /// A completed template task cannot authorize creating a file after cancellation.
    /// </summary>
    [Test]
    public async Task CopyAsync_CanceledAsTemplateCompletes_DoesNotCreateFile()
    {
        using var caller = new CancellationTokenSource();
        var template = new TestDatabase.Template(() =>
        {
            caller.Cancel();
            return Task.FromResult(new byte[] { 1 });
        });
        string destination = Path.Combine(_directory.FullName, "epic.db");

        await Assert.That(() => template.CopyAsync(destination, caller.Token)).Throws<OperationCanceledException>();
        await Assert.That(File.Exists(destination)).IsFalse();

        await template.CopyAsync(destination, TestContext.Current!.Execution.CancellationToken);
        await Assert.That(File.Exists(destination)).IsTrue();
    }

    /// <summary>
    /// A failed publish keeps the existing destination and discards only the staged copy.
    /// </summary>
    [Test]
    public async Task CopyAsync_DestinationAlreadyExists_LeavesOnlyTheOriginalFile(CancellationToken cancellationToken)
    {
        var template = new TestDatabase.Template(() => Task.FromResult(new byte[] { 1 }));
        string destination = Path.Combine(_directory.FullName, "epic.db");
        await File.WriteAllBytesAsync(destination, new byte[] { 2 }, cancellationToken);

        await Assert.That(() => template.CopyAsync(destination, cancellationToken)).Throws<IOException>();

        await Assert.That(await File.ReadAllBytesAsync(destination, cancellationToken)).IsEquivalentTo(new byte[] { 2 });
        await Assert.That(Directory.EnumerateFiles(_directory.FullName)).IsEquivalentTo(new[] { destination });
    }

    /// <summary>
    /// A blocked schema factory cannot hold a caller past cancellation or stop another caller from using the template.
    /// </summary>
    [Test]
    public async Task CopyAsync_ColdFactoryBlocks_CanceledWaiterReturnsBeforeTheBuild(CancellationToken cancellationToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var template = new TestDatabase.Template(() =>
        {
            started.SetResult();
            release.Task.GetAwaiter().GetResult();
            return Task.FromResult(new byte[] { 1 });
        });
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        string kept = Path.Combine(_directory.FullName, "kept.db");
        string canceled = Path.Combine(_directory.FullName, "canceled.db");

        var first = Task.Run(() => template.CopyAsync(kept, cancellationToken), cancellationToken);
        var watchdog = TimeSpan.FromSeconds(10);
        try
        {
            await started.Task.WaitAsync(watchdog, cancellationToken);
            // Bound the call itself. A synchronous wait in CopyAsync would hold this task at the gate.
            Task second = await Task.Factory.StartNew(() => template.CopyAsync(canceled, caller.Token),
                cancellationToken, TaskCreationOptions.None, TaskScheduler.Default).WaitAsync(watchdog, cancellationToken);

            caller.Cancel();
            await Assert.That(() => second.WaitAsync(watchdog, cancellationToken)).Throws<OperationCanceledException>();
            await Assert.That(File.Exists(canceled)).IsFalse();
        }
        finally
        {
            caller.Cancel();
            release.SetResult();
            await first.WaitAsync(watchdog, cancellationToken);
        }

        await Assert.That(File.Exists(kept)).IsTrue();
    }

    /// <summary>
    /// Concurrent callers share a build, and the next callers can share a fresh build after it fails.
    /// </summary>
    [Test]
    public async Task CopyAsync_TemplateBuildFails_NextCallsShareAnotherBuild()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var failedBuild = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        int builds = 0;
        var template = new TestDatabase.Template(() => ++builds == 1 ? failedBuild.Task : retry.Task);
        string first = Path.Combine(_directory.FullName, "first.db");
        string second = Path.Combine(_directory.FullName, "second.db");
        string third = Path.Combine(_directory.FullName, "third.db");

        Task firstCopy = template.CopyAsync(first, token);
        Task secondCopy = template.CopyAsync(second, token);
        failedBuild.SetException(new IOException("The template could not be prepared."));
        await Assert.That(() => firstCopy).ThrowsExactly<IOException>();
        await Assert.That(() => secondCopy).ThrowsExactly<IOException>();
        await Assert.That(File.Exists(first) || File.Exists(second)).IsFalse();

        firstCopy = template.CopyAsync(first, token);
        secondCopy = template.CopyAsync(second, token);
        byte[] expected = [1, 2, 3];
        retry.SetResult(expected);
        await Task.WhenAll(firstCopy, secondCopy);
        await template.CopyAsync(third, token);

        await Assert.That(builds).IsEqualTo(2);
        foreach (string destination in new[] { first, second, third })
        {
            await Assert.That(await File.ReadAllBytesAsync(destination, token)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _directory.Delete(recursive: true);
}
