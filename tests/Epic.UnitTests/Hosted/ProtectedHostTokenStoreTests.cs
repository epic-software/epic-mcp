using System.Text;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Testing;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks the file that keeps a sign-in between runs of local Epic: what is on disk is not readable as a token, and a
/// sign-in for one host is never given for another.
/// </summary>
public sealed class ProtectedHostTokenStoreTests : IDisposable
{
    private const string WindowsOnly = "The sign-in is protected with the data protection of a Windows account.";
    private static readonly DateTimeOffset s_expiry = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("epic-sign-in-");

    /// <summary>
    /// Removes the folder of the test.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task Read_AfterWrite_GivesTheSameSignIn()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName);
        HostTokens kept = TestAuthorizationServer.Issued(s_expiry);
        store.Write(kept);

        // Act
        HostTokens? read = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName).Read();

        // Assert
        await Assert.That(read).IsEqualTo(kept);
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task Write_SignIn_PutsNoTokenAndNoHostNameOnDiskInClearText()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName);

        // Act
        store.Write(TestAuthorizationServer.Issued(s_expiry));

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
    public async Task Read_SignInOfAnotherHostOrClient_GivesNone(string address, string clientId)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName).Write(TestAuthorizationServer.Issued(s_expiry));
        var other = new ProtectedHostTokenStore(Settings(address, clientId), _directory.FullName);

        // Act
        HostTokens? read = other.Read();

        // Assert
        await Assert.That(read).IsNull();
    }

    /// <summary>
    /// The name of the file keeps sign-ins apart. A file that somebody copied under the name of another host is still
    /// not a sign-in for that host, because the host is also inside the protected content.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task Read_FileOfOneHostCopiedUnderTheNameOfAnother_GivesNone()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        HostSettings otherHost = Settings("https://other.test", "client-one");
        new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName).Write(TestAuthorizationServer.Issued(s_expiry));
        string file = _directory.GetFiles().Single().FullName;
        var other = new ProtectedHostTokenStore(otherHost, _directory.FullName);
        other.Write(TestAuthorizationServer.Issued(s_expiry) with { Host = "https://other.test" });
        string otherFile = _directory.GetFiles().Single(candidate => candidate.FullName != file).FullName;
        File.Copy(file, otherFile, overwrite: true);

        // Act
        HostTokens? read = other.Read();

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments("")]
    [Arguments("not a protected file")]
    public async Task Read_DamagedFile_GivesNoSignIn(string content)
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName);
        store.Write(TestAuthorizationServer.Issued(s_expiry));
        File.WriteAllText(_directory.GetFiles().Single().FullName, content);

        // Act
        HostTokens? read = store.Read();

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task Clear_SignedIn_LeavesNoFile()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName);
        store.Write(TestAuthorizationServer.Issued(s_expiry));

        // Act
        store.Clear();

        // Assert
        await Assert.That((store.Read(), _directory.GetFiles().Length)).IsEqualTo((null, 0));
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task Clear_NeverSignedInOnThisPc_DoesNothing()
    {
        // Arrange
        string missing = Path.Combine(_directory.FullName, "never-created");
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, missing);

        // Act
        store.Clear();

        // Assert
        await Assert.That((store.Read(), Directory.Exists(missing))).IsEqualTo((null, false));
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task Write_SignInOfAnotherHost_IsRefused()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), WindowsOnly);
        var store = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName);

        // Act
        Action act = () => store.Write(TestAuthorizationServer.Issued(s_expiry) with { Host = "https://other.test" });

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(_directory.GetFiles()).IsEmpty();
    }

    [Test]
    [EpicRequirement("REQ-C09")]
    public async Task LockAsync_HeldByAnother_WaitsUntilItIsReleased(CancellationToken cancellationToken)
    {
        // Arrange
        var first = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName);
        var second = new ProtectedHostTokenStore(ConnectedIndex.Settings, _directory.FullName);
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

    private static HostSettings Settings(string address, string clientId) =>
        new(HostAddress.TryCreate(address, out HostAddress? host, out _) ? host : throw new InvalidOperationException(), clientId, "sign-in");
}
