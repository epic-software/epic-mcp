using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks the file that keeps a sign-in between runs of local Epic: what is on disk is not readable as a token, a
/// sign-in for one host is never given for another, and another program that has the file open for a moment delays
/// a read, a write or a removal without breaking it.
/// </summary>
public sealed class ProtectedHostTokenStoreTests : IDisposable
{
    private const string WindowsOnly = "The sign-in is protected with the data protection of a Windows account.";
    private static readonly DateTimeOffset s_expiry = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(10);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("epic-sign-in-");

    /// <summary>
    /// Removes the folder of the test.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task ReadAsync_AfterWriteAsync_GivesTheSameSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(TimeProvider.System);
        HostTokens kept = TestAuthorizationServer.Issued(s_expiry);
        await store.WriteAsync(kept);

        // Act
        HostTokens? read = await Store(TimeProvider.System).ReadAsync(cancellationToken);

        // Assert
        await Assert.That(read).IsEqualTo(kept);
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task WriteAsync_SignIn_PutsNoTokenAndNoHostNameOnDiskInClearText()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(TimeProvider.System);

        // Act
        await store.WriteAsync(TestAuthorizationServer.Issued(s_expiry));

        // Assert
        FileInfo[] files = _directory.GetFiles("*", SearchOption.AllDirectories);
        byte[] bytes = [.. files.SelectMany(file => File.ReadAllBytes(file.FullName))];
        string onDisk = Encoding.Latin1.GetString(bytes) + Encoding.Unicode.GetString(bytes) + string.Join(' ', files.Select(file => file.Name));
        await Assert.That(files).Count().IsEqualTo(1);
        await Assert.That(onDisk).DoesNotContain(TestAuthorizationServer.AccessToken).And.DoesNotContain(TestAuthorizationServer.RefreshToken)
            .And.DoesNotContain("epic.test");
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("https://other.test", "client-one")]
    [Arguments("https://epic.test:8443", "client-one")]
    [Arguments("https://epic.test", "client-two")]
    public async Task ReadAsync_SignInOfAnotherHostOrClient_GivesNone(string address, string clientId, CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        await Store(TimeProvider.System).WriteAsync(TestAuthorizationServer.Issued(s_expiry));
        var other = new ProtectedHostTokenStore(Settings(address, clientId), _directory.FullName, TimeProvider.System);

        // Act
        HostTokens? read = await other.ReadAsync(cancellationToken);

        // Assert
        await Assert.That(read).IsNull();
    }

    /// <summary>
    /// A build before sign-ins had a name kept a sign-in without one. That file is still a sign-in, and it is read
    /// without a name.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task ReadAsync_FileKeptBeforeSignInsHadAName_GivesTheSignInWithoutAName(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(TimeProvider.System);
        HostTokens kept = TestAuthorizationServer.Issued(s_expiry);
        await store.WriteAsync(kept);
        if (OperatingSystem.IsWindows())
        {
            byte[] earlier = JsonSerializer.SerializeToUtf8Bytes(
                new { kept.Host, kept.ClientId, kept.AccessToken, kept.RefreshToken, kept.ExpiresAt, kept.TokenEndpoint });
            await File.WriteAllBytesAsync(SignInFile(),
                ProtectedData.Protect(earlier, Encoding.UTF8.GetBytes("Epic.Infra.Hosted.SignIn.Cache.v1"), DataProtectionScope.CurrentUser), cancellationToken);
        }

        // Act
        HostTokens? read = await store.ReadAsync(cancellationToken);

        // Assert
        await Assert.That(read).IsEqualTo(kept with { SignIn = null });
    }

    /// <summary>
    /// The name of the file keeps sign-ins apart. A file that somebody copied under the name of another host is still
    /// not a sign-in for that host, because the host is also inside the protected content.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ReadAsync_FileOfOneHostCopiedUnderTheNameOfAnother_GivesNone(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        HostSettings otherHost = Settings("https://other.test", "client-one");
        await Store(TimeProvider.System).WriteAsync(TestAuthorizationServer.Issued(s_expiry));
        string file = _directory.GetFiles().Single().FullName;
        var other = new ProtectedHostTokenStore(otherHost, _directory.FullName, TimeProvider.System);
        await other.WriteAsync(TestAuthorizationServer.Issued(s_expiry) with { Host = "https://other.test" });
        string otherFile = _directory.GetFiles().Single(candidate => candidate.FullName != file).FullName;
        File.Copy(file, otherFile, overwrite: true);

        // Act
        HostTokens? read = await other.ReadAsync(cancellationToken);

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("")]
    [Arguments("not a protected file")]
    public async Task ReadAsync_DamagedFile_GivesNoSignIn(string content, CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(TimeProvider.System);
        await store.WriteAsync(TestAuthorizationServer.Issued(s_expiry));
        File.WriteAllText(SignInFile(), content);

        // Act
        HostTokens? read = await store.ReadAsync(cancellationToken);

        // Assert
        await Assert.That(read).IsNull();
    }

    /// <summary>
    /// Another program, such as a virus scanner, can have the file open alone for a moment. A read waits for it
    /// instead of answering that there is no sign-in.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task ReadAsync_FileInUseByAnotherProgramForAMoment_GivesTheSignInOnceItIsFree(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var clock = new SignalingClock();
        ProtectedHostTokenStore store = Store(clock);
        HostTokens kept = TestAuthorizationServer.Issued(s_expiry);
        await store.WriteAsync(kept);
        await using var scanner = new FileStream(SignInFile(), FileMode.Open, FileAccess.Read, FileShare.None);
        Task<HostTokens?> reading = store.ReadAsync(cancellationToken);
        await clock.Waiting.WaitAsync(s_bound, cancellationToken);

        // Act
        await scanner.DisposeAsync();
        clock.Advance(TimeSpan.FromSeconds(1));
        HostTokens? read = await reading.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That(read).IsEqualTo(kept);
    }

    /// <summary>
    /// A file that stays in use is not "no sign-in": that would send the person to sign in again for nothing.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task ReadAsync_FileStaysInUseByAnotherProgram_IsKeptSignInUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(new NoWaitClock());
        await store.WriteAsync(TestAuthorizationServer.Issued(s_expiry));
        using var scanner = new FileStream(SignInFile(), FileMode.Open, FileAccess.Read, FileShare.None);

        // Act
        Func<Task<HostTokens?>> act = () => store.ReadAsync(cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.InnerException?.GetType())).IsEqualTo((HostUnavailableReason.KeptSignInUnavailable, typeof(IOException)));
    }

    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task ReadAsync_StoppedWhileTheFileIsInUse_StopsWaiting(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var clock = new SignalingClock();
        ProtectedHostTokenStore store = Store(clock);
        await store.WriteAsync(TestAuthorizationServer.Issued(s_expiry));
        using var scanner = new FileStream(SignInFile(), FileMode.Open, FileAccess.Read, FileShare.None);
        using var stop = new CancellationTokenSource();
        Task<HostTokens?> reading = store.ReadAsync(stop.Token);
        await clock.Waiting.WaitAsync(s_bound, cancellationToken);

        // Act
        await stop.CancelAsync();

        // Assert
        await Assert.That(() => reading.WaitAsync(s_bound, cancellationToken)).Throws<OperationCanceledException>();
    }

    /// <summary>
    /// Windows refuses to replace a file that another program reads. Another local Epic that reads the sign-in is
    /// such a program.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task WriteAsync_FileReadByAnotherProgramForAMoment_ReplacesTheSignInOnceItIsFree(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var clock = new SignalingClock();
        ProtectedHostTokenStore store = Store(clock);
        await store.WriteAsync(TestAuthorizationServer.Issued(s_expiry));
        HostTokens renewed = TestAuthorizationServer.Issued(s_expiry.AddHours(1)) with { AccessToken = "renewed-access", RefreshToken = "renewed-refresh" };
        await using var reader = new FileStream(SignInFile(), FileMode.Open, FileAccess.Read, FileShare.Read);
        Task writing = store.WriteAsync(renewed);
        await clock.Waiting.WaitAsync(s_bound, cancellationToken);

        // Act
        await reader.DisposeAsync();
        clock.Advance(TimeSpan.FromSeconds(1));
        await writing.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That((await store.ReadAsync(cancellationToken), _directory.GetFiles().Length)).IsEqualTo((renewed, 1));
    }

    /// <summary>
    /// The draft of a write holds the tokens too, so it does not stay behind when the write fails.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task WriteAsync_FileStaysInUseByAnotherProgram_IsKeptSignInUnavailableKeepsTheFormerSignInAndLeavesNoDraft(
        CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(new NoWaitClock());
        HostTokens former = TestAuthorizationServer.Issued(s_expiry);
        await store.WriteAsync(former);
        await using var reader = new FileStream(SignInFile(), FileMode.Open, FileAccess.Read, FileShare.Read);

        // Act
        Func<Task> act = () => store.WriteAsync(former with { AccessToken = "renewed-access", RefreshToken = "renewed-refresh" });

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That(failure.Reason).IsEqualTo(HostUnavailableReason.KeptSignInUnavailable);
        await Assert.That((await store.ReadAsync(cancellationToken), _directory.GetFiles().Length)).IsEqualTo((former, 1));
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task ClearAsync_SignedIn_LeavesNoFile(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(TimeProvider.System);
        await store.WriteAsync(TestAuthorizationServer.Issued(s_expiry));

        // Act
        await store.ClearAsync();

        // Assert
        await Assert.That((await store.ReadAsync(cancellationToken), _directory.GetFiles().Length)).IsEqualTo((null, 0));
    }

    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task ClearAsync_FileReadByAnotherProgramForAMoment_RemovesTheSignInOnceItIsFree(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var clock = new SignalingClock();
        ProtectedHostTokenStore store = Store(clock);
        await store.WriteAsync(TestAuthorizationServer.Issued(s_expiry));
        await using var reader = new FileStream(SignInFile(), FileMode.Open, FileAccess.Read, FileShare.Read);
        Task clearing = store.ClearAsync();
        await clock.Waiting.WaitAsync(s_bound, cancellationToken);

        // Act
        await reader.DisposeAsync();
        clock.Advance(TimeSpan.FromSeconds(1));
        await clearing.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That(_directory.GetFiles()).IsEmpty();
    }

    /// <summary>
    /// A write that ended between its draft and the move, because its process ended or the move failed, leaves a
    /// draft that holds tokens. A sign-out removes those of this host and leaves those of another host alone.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task ClearAsync_DraftsThatAWriteLeftBehind_RemovesThoseOfThisHostOnly()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(TimeProvider.System);
        await store.WriteAsync(TestAuthorizationServer.Issued(s_expiry));
        string file = SignInFile();
        var other = new ProtectedHostTokenStore(Settings("https://other.test", "client-one"), _directory.FullName, TimeProvider.System);
        await other.WriteAsync(TestAuthorizationServer.Issued(s_expiry) with { Host = "https://other.test" });
        string otherFile = _directory.GetFiles().Single(candidate => candidate.FullName != file).Name;
        File.WriteAllBytes($"{file}.0123456789abcdef0123456789abcdef.tmp", [1, 2, 3]);
        File.WriteAllBytes($"{file}.fedcba9876543210fedcba9876543210.tmp", [4, 5, 6]);
        File.WriteAllBytes(Path.Combine(_directory.FullName, $"{otherFile}.0123456789abcdef0123456789abcdef.tmp"), [7, 8, 9]);

        // Act
        await store.ClearAsync();

        // Assert
        await Assert.That(_directory.GetFiles().Select(remaining => remaining.Name))
            .IsEquivalentTo([otherFile, $"{otherFile}.0123456789abcdef0123456789abcdef.tmp"]);
    }

    /// <summary>
    /// Another program keeps a draft open that an earlier write left. The removal fails, and the sign-in is still there:
    /// a failure never means that the person was signed out all the same. Once the draft is free, the removal works.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task ClearAsync_DraftStaysInUseByAnotherProgram_IsKeptSignInUnavailableAndKeepsTheSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(new NoWaitClock());
        HostTokens kept = TestAuthorizationServer.Issued(s_expiry);
        await store.WriteAsync(kept);
        string draft = $"{SignInFile()}.0123456789abcdef0123456789abcdef.tmp";
        File.WriteAllBytes(draft, [1, 2, 3]);
        await using var scanner = new FileStream(draft, FileMode.Open, FileAccess.Read, FileShare.Read);

        // Act
        Func<Task> act = () => store.ClearAsync();

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, await store.ReadAsync(cancellationToken))).IsEqualTo((HostUnavailableReason.KeptSignInUnavailable, kept));
        await scanner.DisposeAsync();
        await store.ClearAsync();
        await Assert.That(_directory.GetFiles()).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task ClearAsync_NeverSignedInOnThisPc_DoesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        string missing = Path.Combine(_directory.FullName, "never-created");
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, missing, TimeProvider.System);

        // Act
        await store.ClearAsync();

        // Assert
        await Assert.That((await store.ReadAsync(cancellationToken), Directory.Exists(missing))).IsEqualTo((null, false));
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task WriteAsync_SignInOfAnotherHost_IsRefused()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(TimeProvider.System);

        // Act
        Func<Task> act = () => store.WriteAsync(TestAuthorizationServer.Issued(s_expiry) with { Host = "https://other.test" });

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(_directory.GetFiles()).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task LockAsync_HeldByAnother_WaitsUntilItIsReleased(CancellationToken cancellationToken)
    {
        // Arrange
        ProtectedHostTokenStore first = Store(TimeProvider.System);
        ProtectedHostTokenStore second = Store(TimeProvider.System);
        IDisposable held = await first.LockAsync(cancellationToken);
        Task<IDisposable> waiting = second.LockAsync(cancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
        bool waited = !waiting.IsCompleted;

        // Act
        held.Dispose();
        using IDisposable taken = await waiting;

        // Assert
        await Assert.That(waited).IsTrue();
    }

    /// <summary>
    /// After the last holder closed the lock file, Windows removes it only once every other program that opened it,
    /// such as a scanner, closed it too. Until then opening it is refused as access denied. That is a lock in use, not
    /// a failure.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task LockAsync_LockFileStillBeingRemoved_TakesTheLockOnceItIsGone(CancellationToken cancellationToken)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        ProtectedHostTokenStore store = Store(TimeProvider.System);
        string lockFile;
        using (await store.LockAsync(cancellationToken))
        {
            lockFile = _directory.GetFiles("*.lock").Single().FullName;
        }

        await using var holder = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1,
            FileOptions.DeleteOnClose);
        await using var scanner = new FileStream(lockFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await holder.DisposeAsync();
        Task<IDisposable> locking = store.LockAsync(cancellationToken);
        await scanner.DisposeAsync();

        // Act
        using IDisposable taken = await locking.WaitAsync(s_bound, cancellationToken);

        // Assert
        await Assert.That(File.Exists(lockFile)).IsTrue();
    }

    /// <summary>
    /// A record prints its members. This one holds two secrets, so its text form names neither.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ToString_SignIn_HoldsNoToken()
    {
        // Arrange
        HostTokens tokens = TestAuthorizationServer.Issued(s_expiry);

        // Act
        string text = $"{tokens}";

        // Assert
        await Assert.That(text).Contains("https://epic.test").And.DoesNotContain(TestAuthorizationServer.AccessToken)
            .And.DoesNotContain(TestAuthorizationServer.RefreshToken);
    }

    private ProtectedHostTokenStore Store(TimeProvider clock) => new(ConnectedIndex.Settings, _directory.FullName, clock);

    private string SignInFile() => _directory.GetFiles("*.signin").Single().FullName;

    private static HostSettings Settings(string address, string clientId) =>
        new(HostAddress.TryCreate(address, out HostAddress? host, out _) ? host : throw new InvalidOperationException(), clientId, "sign-in");

    /// <summary>
    /// A clock of fake time that tells when the store starts to wait on it, so a test can free the file during the
    /// wait and then let the time pass.
    /// </summary>
    private sealed class SignalingClock : FakeTimeProvider
    {
        private readonly TaskCompletionSource _waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Gets a task that completes when the store starts its first wait.
        /// </summary>
        internal Task Waiting => _waiting.Task;

        /// <inheritdoc/>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _waiting.TrySetResult();
            return timer;
        }
    }
}
