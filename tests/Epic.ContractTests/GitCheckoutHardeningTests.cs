using System.Diagnostics;
using System.Text;
using Epic.Infra.Git;
using Epic.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that reading a registered checkout runs no command its own Git configuration names.
/// </summary>
/// <remarks>
/// A folder that its user did not clone can carry any configuration. Each test gives the checkout a command
/// that writes a marker file and then reads the checkout through the production adapter with real Git.
/// </remarks>
[Property("Requirement", "git-checkout-hardening")]
[NotInParallel]
public sealed class GitCheckoutHardeningTests
{
    private static readonly string[] s_identity = ["-c", "user.name=Fixture", "-c", "user.email=fixture@example.com", "-c", "commit.gpgsign=false", "-c", "core.autocrlf=false"];

    private GitRepositoryDiffReader Sut { get; } = new GitRepositoryDiffReader();

    /// <summary>
    /// Status and diff run the clean command of a filter driver, so a driver the checkout configures must stay off.
    /// </summary>
    [Test]
    public async Task Changes_DoNotRunAFilterCommandFromTheCheckoutConfiguration(CancellationToken cancellationToken)
    {
        // Arrange
        using var checkout = new GitCheckoutFixture();
        await checkout.CommitAsync("tracked.txt", "before\n", s_identity, cancellationToken);
        await checkout.GitAsync(["config", "filter.probe.clean", checkout.MarkerCommand + "; cat"], cancellationToken);
        await checkout.GitAsync(["config", "filter.probe.smudge", checkout.MarkerCommand + "; cat"], cancellationToken);
        await checkout.GitAsync(["config", "filter.probe.required", "true"], cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(checkout.Path, "tracked.txt"), "after\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(checkout.Path, "untracked.txt"), "new\n", cancellationToken);

        // Act
        RepositoryChangeList changes = await Sut.ListAsync(checkout.Path, "workingTree", null, cancellationToken);
        RepositoryPatch tracked = await Sut.PatchAsync(checkout.Path, changes, changes.Files.Single(file => file.Path == "tracked.txt"), cancellationToken);
        RepositoryPatch untracked = await Sut.PatchAsync(checkout.Path, changes, changes.Files.Single(file => file.Path == "untracked.txt"), cancellationToken);

        // Assert
        await Assert.That(File.Exists(checkout.Marker)).IsFalse();
        await Assert.That(tracked.State).IsEqualTo("text");
        await Assert.That(tracked.Text!).Contains("+after", StringComparison.Ordinal);
        await Assert.That(untracked.State).IsEqualTo("text");
        // A plain Git read of the same checkout does run the command, so this fixture can show a regression.
        await checkout.GitAsync(["diff"], cancellationToken);
        await Assert.That(File.Exists(checkout.Marker)).IsTrue();
    }

    /// <summary>
    /// Log and show start the configured signature program when the checkout turns signature display on.
    /// </summary>
    [Test]
    public async Task Commits_DoNotRunTheSignatureProgramFromTheCheckoutConfiguration(CancellationToken cancellationToken)
    {
        // Arrange
        using var checkout = new GitCheckoutFixture();
        await checkout.CommitAsync("tracked.txt", "before\n", s_identity, cancellationToken);
        string signed = await checkout.AddSignedCommitAsync(cancellationToken);
        await checkout.GitAsync(["config", "log.showSignature", "true"], cancellationToken);
        await checkout.GitAsync(["config", "gpg.program", checkout.WriteMarkerProgram()], cancellationToken);

        // Act
        RepositoryCommit[] commits = await Sut.CommitsAsync(checkout.Path, signed[..12], cancellationToken);

        // Assert
        await Assert.That(File.Exists(checkout.Marker)).IsFalse();
        await Assert.That(commits.Select(commit => commit.Sha)).Contains(signed);
        // A plain Git read of the same checkout does start the program, so this fixture can show a regression.
        await checkout.GitAsync(["log", "--max-count=1", "--format=%H"], cancellationToken);
        await Assert.That(File.Exists(checkout.Marker)).IsTrue();
    }

    /// <summary>
    /// A command that did start must not find the provider tokens or the UI secret of the host.
    /// </summary>
    [Test]
    public async Task GitStart_RemovesHostSettingsFromTheEnvironment()
    {
        // Arrange
        string token = "EPIC_FIXTURE_" + Guid.NewGuid().ToString("N");
        string secret = "MCP_FIXTURE_" + Guid.NewGuid().ToString("N");
        string unrelated = "FIXTURE_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(token, "value");
        Environment.SetEnvironmentVariable(secret, "value");
        Environment.SetEnvironmentVariable(unrelated, "value");
        try
        {
            // Act
            ProcessStartInfo start = GitDiffCommand.Prepare(Path.GetTempPath(), ["status"]);

            // Assert
            await Assert.That(start.Environment.ContainsKey(token)).IsFalse();
            await Assert.That(start.Environment.ContainsKey(secret)).IsFalse();
            await Assert.That(start.Environment.ContainsKey(unrelated)).IsTrue();
        }
        finally
        {
            Environment.SetEnvironmentVariable(token, null);
            Environment.SetEnvironmentVariable(secret, null);
            Environment.SetEnvironmentVariable(unrelated, null);
        }
    }
}

/// <summary>
/// Builds a real checkout in a temporary folder and removes it, including Git's read-only object files.
/// </summary>
internal sealed class GitCheckoutFixture : IDisposable
{
    private readonly string _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "epic-contracts", Guid.NewGuid().ToString("N"));

    internal GitCheckoutFixture()
    {
        Path = Directory.CreateDirectory(System.IO.Path.Combine(_root, "checkout")).FullName;
        Marker = System.IO.Path.Combine(_root, "marker.txt");
    }

    /// <summary>
    /// The checkout root.
    /// </summary>
    internal string Path { get; }

    /// <summary>
    /// The file that exists only when a configured command ran.
    /// </summary>
    internal string Marker { get; }

    /// <summary>
    /// A shell command that creates the marker. Git starts filter commands through a shell on every platform.
    /// </summary>
    internal string MarkerCommand => "echo ran >> \"" + Marker.Replace('\\', '/') + "\"";

    /// <summary>
    /// Writes a program that creates the marker and fails, as a signature program that cannot verify would.
    /// </summary>
    /// <returns>The program path in the form Git accepts on every platform.</returns>
    internal string WriteMarkerProgram()
    {
        string program = System.IO.Path.Combine(_root, "signature-program.sh");
        File.WriteAllText(program, "#!/bin/sh\n" + MarkerCommand + "\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return program.Replace('\\', '/');
    }

    /// <summary>
    /// Commits with a local fixture identity independent of user signing and line-ending preferences.
    /// </summary>
    internal Task CommitAsync(string file, string content, CancellationToken cancellationToken) =>
        CommitAsync(file, content, ["-c", "user.name=Fixture", "-c", "user.email=fixture@example.com",
            "-c", "commit.gpgsign=false", "-c", "core.autocrlf=false"], cancellationToken);

    /// <summary>
    /// Creates the repository on first use and commits one file.
    /// </summary>
    internal async Task CommitAsync(string file, string content, string[] identity, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(System.IO.Path.Combine(Path, ".git")))
        {
            await GitAsync(["init", "--template=", "-b", "main"], cancellationToken);
            await File.WriteAllTextAsync(System.IO.Path.Combine(Path, ".gitattributes"), "*.txt filter=probe\n", cancellationToken);
        }

        await File.WriteAllTextAsync(System.IO.Path.Combine(Path, file), content, cancellationToken);
        await GitAsync([.. identity, "add", "--", "."], cancellationToken);
        await GitAsync([.. identity, "commit", "--quiet", "--message", "Add " + file], cancellationToken);
    }

    /// <summary>
    /// Adds a commit that carries a signature header, so signature display has something to verify.
    /// </summary>
    /// <returns>The full commit ID, which the main branch then points at.</returns>
    internal async Task<string> AddSignedCommitAsync(CancellationToken cancellationToken)
    {
        string tree = await GitAsync(["rev-parse", "HEAD^{tree}"], cancellationToken);
        string parent = await GitAsync(["rev-parse", "HEAD"], cancellationToken);
        string commit = $"tree {tree}\nparent {parent}\nauthor Fixture <fixture@example.com> 1700000000 +0000\n"
            + "committer Fixture <fixture@example.com> 1700000000 +0000\n"
            + "gpgsig -----BEGIN PGP SIGNATURE-----\n \n fixture\n -----END PGP SIGNATURE-----\n\nSigned fixture commit\n";
        string signed = await GitAsync(["hash-object", "-t", "commit", "-w", "--stdin"], cancellationToken, commit);
        await GitAsync(["update-ref", "refs/heads/main", signed], cancellationToken);
        return signed;
    }

    /// <summary>
    /// Runs Git in the checkout for test setup and fails the test when Git refuses.
    /// </summary>
    internal async Task<string> GitAsync(string[] arguments, CancellationToken cancellationToken, string? input = null)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = Path,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        if (input is not null)
        {
            await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
        }

        process.StandardInput.Close();
        Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
        string output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return process.ExitCode == 0
            ? output.Trim()
            : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {await error}");
    }

    public void Dispose()
    {
        // Git marks object files read-only, which stops a recursive delete on Windows.
        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }
}
