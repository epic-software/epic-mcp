using System.Diagnostics;
using System.Reflection;
using Xunit;

namespace Epic.Architecture.Tests;

/// <summary>
/// Shares package preparation across process suites, including individual IDE test runs.
/// </summary>
[CollectionDefinition(Name)]
public sealed class PublishedPackagesCollection : ICollectionFixture<PublishedPackages>
{
    /// <summary>
    /// Keeps process suites on one package fixture without involving source-only checks.
    /// </summary>
    public const string Name = "Published packages";
}

/// <summary>
/// Uses the release publisher so tests exercise the same module layout as shipped packages.
/// </summary>
public sealed class PublishedPackages : IAsyncLifetime
{
    /// <summary>
    /// Isolates packages from local deployments and earlier test runs.
    /// </summary>
    internal static string Root { get; } = Path.Combine(ServerProcess.Repository, "artifacts", "tests", "packages-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Prepares both package variants before a process test can launch a host.
    /// </summary>
    public async Task InitializeAsync()
    {
        await PublishAsync("epic", fixtures: false);
        await PublishAsync("fixtures", fixtures: true);
    }

    /// <summary>
    /// Prevents published binaries from accumulating between test runs.
    /// </summary>
    public Task DisposeAsync()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        return Task.CompletedTask;
    }

    private static async Task PublishAsync(string name, bool fixtures)
    {
        var start = new ProcessStartInfo("pwsh")
        {
            WorkingDirectory = ServerProcess.Repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-NoLogo", "-NoProfile", "-NonInteractive", "-File", Path.Combine(ServerProcess.Repository, "scripts", "Publish-Epic.ps1"),
            "-Dotnet", ServerProcess.Dotnet, "-Output", Path.GetRelativePath(ServerProcess.Repository, Path.Combine(Root, name)),
            "-Configuration", typeof(PublishedPackages).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration
        }) start.ArgumentList.Add(argument);
        start.Environment["ArtifactsPath"] = Path.Combine(Root, "build", name);
        if (fixtures) start.ArgumentList.Add("-FixtureModules");

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Package preparation failed for {name} (exit {process.ExitCode}).{Environment.NewLine}{await output}{await error}");
    }
}
