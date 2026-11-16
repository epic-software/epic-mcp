using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Testing;
using Xunit;

namespace Epic.Process.Tests;

/// <summary>
/// Retains the existing execution order while all process cases consume the same prepared packages.
/// </summary>
[CollectionDefinition(Name)]
public sealed class PreparedPackagesCollection : ICollectionFixture<PreparedPackages>
{
    /// <summary>
    /// Shares immutable packages without sharing each case's database or host.
    /// </summary>
    public const string Name = "Prepared packages";
}

/// <summary>
/// Requires explicit preparation so test discovery and fixture creation cannot hide package builds.
/// </summary>
public sealed class PreparedPackages : IAsyncLifetime
{
    private const string PreparationCommand = "Run ./epic.ps1 test -Suite integration to prepare and run the process stage.";

    /// <summary>
    /// Selects only the package directory explicitly supplied by the stage or an IDE session.
    /// </summary>
    internal static string Root { get; } = ResolveRoot();

    /// <summary>
    /// Keeps mutable evidence outside the published packages and within the owned integration run.
    /// </summary>
    internal static string WorkRoot => Path.Combine(Path.GetDirectoryName(Root)!, "work");

    /// <summary>
    /// Rejects missing packages, configuration mismatches and stale binaries before any host starts.
    /// </summary>
    /// <returns>Completion after the prepared outputs match the executing test build.</returns>
    /// <exception cref="InvalidOperationException">Preparation is missing or does not match this test build.</exception>
    public ValueTask InitializeAsync()
    {
        string metadataPath = Path.Combine(Root, "preparation.json");
        RequireFile(metadataPath);
        using var metadata = JsonDocument.Parse(File.ReadAllText(metadataPath));
        string configuration = typeof(PreparedPackages).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        string platform = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "macos";
        if (metadata.RootElement.GetProperty("configuration").GetString() != configuration
            || metadata.RootElement.GetProperty("platform").GetString() != platform)
        {
            throw new InvalidOperationException("Prepared packages do not match the test configuration or platform. " + PreparationCommand);
        }

        RequireFile(Path.Combine(Root, "epic", "Epic.Mcp.Host.dll"));
        RequireFile(Path.Combine(Root, "epic", "Epic.Database.Migrations.dll"));
        RequireFile(Path.Combine(Root, "fixtures", "Epic.CompositionHost.dll"));
        foreach (string package in new[] { "epic", "fixtures" })
        {
            foreach (string assembly in Directory.EnumerateFiles(Path.Combine(Root, package), "Epic.*.dll"))
            {
                string current = Path.Combine(AppContext.BaseDirectory, Path.GetFileName(assembly));
                if (File.Exists(current) && !SHA256.HashData(File.ReadAllBytes(current)).AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(assembly))))
                {
                    throw new InvalidOperationException($"Prepared assembly {Path.GetFileName(assembly)} differs from the test build. " + PreparationCommand);
                }
            }
        }

        Directory.CreateDirectory(WorkRoot);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Leaves artifacts available for diagnosis and explicitly configured IDE runs.
    /// </summary>
    /// <returns>Completion without changing the prepared outputs.</returns>
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static void RequireFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException($"Prepared integration file is missing: {path}. " + PreparationCommand);
        }
    }

    private static string ResolveRoot()
    {
        string? value = Environment.GetEnvironmentVariable("EPIC_TEST_PACKAGE_ROOT");
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
        {
            throw new InvalidOperationException("EPIC_TEST_PACKAGE_ROOT must select an absolute prepared package directory. " + PreparationCommand);
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        string allowed = Path.GetFullPath(Path.Combine(RepositoryPaths.Root, "artifacts", "integration")) + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!root.StartsWith(allowed, comparison))
        {
            throw new InvalidOperationException("Prepared test packages must stay inside artifacts/integration. " + PreparationCommand);
        }

        return root;
    }
}
