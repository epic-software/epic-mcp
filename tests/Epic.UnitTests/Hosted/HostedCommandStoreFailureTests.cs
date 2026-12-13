using System.Net.Sockets;
using System.Security.Cryptography;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Mcp.Host.Hosted;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Runs the two commands of connected mode when the kept sign-in cannot be changed on this PC, or when this PC fails
/// them otherwise: the command says why in one line, ends with exit code 1 and never crashes.
/// </summary>
public sealed class HostedCommandStoreFailureTests : IDisposable
{
    private const string WindowsOnly = "The sign-in is protected with the data protection of a Windows account.";
    private static readonly string[] s_signIn = ["sign-in", "--host", "https://epic.test", "--client-id", "client-one"];
    private static readonly string[] s_signOut = ["sign-out", "--host", "https://epic.test", "--client-id", "client-one"];
    private static readonly RunningProgram s_program = RunningProgram.Of(@"C:\Users\person\AppData\Local\EpicMcp\current\Epic.Mcp.Host.exe",
        @"C:\Users\person\AppData\Local\EpicMcp\current\");
    private static readonly DateTimeOffset s_expiry = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(20);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("epic-sign-in-");

    /// <summary>
    /// Removes the folder of the test.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);

    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task RunAsync_SignOutWhileAnotherProgramKeepsTheFileOpen_FailsInOneLineAndKeepsTheSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        using var server = new TestAuthorizationServer();
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName, new NoWaitClock());
        HostTokens kept = TestAuthorizationServer.Issued(s_expiry);
        await store.WriteAsync(kept);
        await using var reader = new FileStream(SignInFile(), FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signOut, s_program, _ => null, output, errors, _ => { }, Replace(server, store), cancellationToken);

        // Assert
        await Assert.That((exitCode, $"{output}", Lines(errors))).IsEqualTo((1, "", 1));
        await Assert.That($"{errors}").Contains("could not remove the sign-in");
        await Assert.That(await store.ReadAsync(cancellationToken)).IsEqualTo(kept);
    }

    /// <summary>
    /// A write that failed earlier left a draft, and another program has that draft open. The sign-out fails and says that
    /// the kept sign-in stays, which is so.
    /// </summary>
    /// <param name="cancellationToken">Cancels the command when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task RunAsync_SignOutWhileAnotherProgramKeepsADraftOpen_FailsInOneLineAndKeepsTheSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        using var server = new TestAuthorizationServer();
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName, new NoWaitClock());
        HostTokens kept = TestAuthorizationServer.Issued(s_expiry);
        await store.WriteAsync(kept);
        string draft = $"{SignInFile()}.0123456789abcdef0123456789abcdef.tmp";
        File.WriteAllBytes(draft, [1, 2, 3]);
        await using var scanner = new FileStream(draft, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signOut, s_program, _ => null, output, errors, _ => { }, Replace(server, store), cancellationToken);

        // Assert
        await Assert.That((exitCode, $"{output}", Lines(errors))).IsEqualTo((1, "", 1));
        await Assert.That($"{errors}").Contains("could not remove the sign-in").And.Contains("The kept sign-in, if any, stays");
        await Assert.That(await store.ReadAsync(cancellationToken)).IsEqualTo(kept);
    }

    /// <summary>
    /// The authorization server already redeemed the code when the sign-in turns out not to fit in the file. The
    /// command says that it could not keep the sign-in, and does not claim that it stopped before anything happened.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task RunAsync_SignInThatCannotBeKeptAfterTheCodeWasRedeemed_FailsInOneLineAndKeepsTheFormerSignIn(
        CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        using var server = new TestAuthorizationServer();
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName, new NoWaitClock());
        HostTokens former = TestAuthorizationServer.Issued(s_expiry) with { AccessToken = "former-access", RefreshToken = "former-refresh" };
        await store.WriteAsync(former);
        await using var reader = new FileStream(SignInFile(), FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new StringWriter();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signIn, s_program, _ => null, output, errors, server.Browser(), Replace(server, store), cancellationToken);

        // Assert
        await Assert.That((exitCode, Lines(errors), server.Requests.Count(request => request.Form.GetValueOrDefault("grant_type") == "authorization_code")))
            .IsEqualTo((1, 1, 1));
        await Assert.That($"{errors}").Contains("could not keep the sign-in").And.DoesNotContain("Nothing was stored");
        await Assert.That($"{output}").DoesNotContain("Signed in.");
        await Assert.That((await store.ReadAsync(cancellationToken), _directory.GetFiles().Length)).IsEqualTo((former, 1));
    }

    /// <summary>
    /// A failure of this PC rather than of the host: a file that cannot be changed, a protection that fails, or a
    /// loopback port that cannot be opened.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    [Arguments(typeof(IOException))]
    [Arguments(typeof(UnauthorizedAccessException))]
    [Arguments(typeof(CryptographicException))]
    [Arguments(typeof(SocketException))]
    public async Task RunAsync_SignOutThatThisPcFails_FailsInOneLine(Type failure, CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        var store = new MemoryHostTokenStore { Tokens = TestAuthorizationServer.Issued(s_expiry), Failure = (Exception)Activator.CreateInstance(failure)! };
        using var output = new StringWriter();
        using var errors = new StringWriter();

        // Act
        int exitCode = await HostedCommand.RunAsync(s_signOut, s_program, _ => null, output, errors, _ => { }, Replace(server, store), cancellationToken);

        // Assert
        await Assert.That((exitCode, $"{output}", Lines(errors))).IsEqualTo((1, "", 1));
        await Assert.That($"{errors}").Contains("on this PC");
    }

    /// <summary>
    /// The person stops a sign-out that waits for a renewal of a running local Epic. The sign-in was not removed, and
    /// the command says so.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task RunAsync_SignOutStoppedWhileARenewalIsInProgress_SaysTheSignInWasNotRemoved(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new TestAuthorizationServer();
        HostTokens kept = TestAuthorizationServer.Issued(s_expiry);
        var store = new MemoryHostTokenStore { Tokens = kept };
        using IDisposable renewal = await store.LockAsync(cancellationToken);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.LockRequested = () => asked.TrySetResult();
        using var errors = new StringWriter();
        using var stop = new CancellationTokenSource();
        Task<int> running = HostedCommand.RunAsync(s_signOut, s_program, _ => null, TextWriter.Null, errors, _ => { }, Replace(server, store), stop.Token);
        await asked.Task.WaitAsync(s_bound, cancellationToken);

        // Act
        await stop.CancelAsync();
        int exitCode = await running.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That((exitCode, Lines(errors), store.Tokens)).IsEqualTo((1, 1, kept));
        await Assert.That($"{errors}").Contains("not removed").And.DoesNotContain("Nothing was stored");
    }

    private string SignInFile() => _directory.GetFiles("*.signin").Single().FullName;

    private static int Lines(StringWriter writer) => $"{writer}".Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length;

    private static Action<IServiceCollection> Replace(TestAuthorizationServer server, IHostTokenStore store) => services =>
    {
        services.AddSingleton(new HostTransport(server, TimeSpan.FromSeconds(30)));
        services.AddSingleton(store);
    };
}
