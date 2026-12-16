using System.Diagnostics;
using System.Globalization;

namespace Epic.Process.Tests;

[Property("Boundary", "Process")]
[ParallelGroup("Published hosts")]
public sealed class ServerProcessLifecycleTests
{
    /// <summary>
    /// Keeps the child output available when a startup probe needs to terminate a stuck child.
    /// </summary>
    [Test]
    [Property("Requirement", "test-execution")]
    public async Task CaptureFailedStartAsync_WhenCanceled_JoinsChildAndRetainsBothStreams(CancellationToken cancellationToken)
    {
        string evidence = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".startup");
        string marker = evidence + ".ready";
        var start = new ProcessStartInfo(ServerProcess.Dotnet)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add(Path.Combine(ServerProcess.FixtureRoot, "Epic.CompositionHost.dll"));
        start.Environment["EPIC_FIXTURE"] = "blocking-startup";
        start.Environment["EPIC_FIXTURE_STARTUP_FILE"] = marker;
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<(int ExitCode, string Error, string Output)> pending = ServerProcess.CaptureFailedStartAsync(start, evidence, caller.Token);

        try
        {
            string[] lines = await FileEvidence.WaitForLinesAsync(marker, 1, cancellationToken);
            using var child = System.Diagnostics.Process.GetProcessById(int.Parse(lines[0], CultureInfo.InvariantCulture));
            await caller.CancelAsync();
            await Task.WhenAny(pending).WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            await Assert.That(() => pending).Throws<OperationCanceledException>();
            await Assert.That(child.HasExited).IsTrue();
        }
        finally
        {
            if (!pending.IsCompleted)
            {
                await caller.CancelAsync();
                await Task.WhenAny(pending).WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
            }
        }

        await Assert.That(await File.ReadAllTextAsync(evidence + ".stderr.log", cancellationToken)).Contains("Startup probe stderr.");
        await Assert.That(await File.ReadAllTextAsync(evidence + ".stdout.log", cancellationToken)).Contains("Startup probe stdout.");
    }
}
