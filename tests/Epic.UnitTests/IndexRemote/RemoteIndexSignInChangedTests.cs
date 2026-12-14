using Epic.Index;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks what a person reads when the host refused the sign-in of an Index operation and somebody signed in again on
/// this PC in the meantime.
/// </summary>
public sealed class RemoteIndexSignInChangedTests
{
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000d1");

    private static ConnectedIndex Sut(ScriptedHost host) => new(host, new ReplacedSignIn());

    /// <summary>
    /// The host works, so the person is told that the sign-in changed and what to do. A message that the host could not
    /// be used would send them to look at the host. The message speaks of its one request: an operation can have sent
    /// others before it, and its caller recognises the case by the reason behind the failure.
    /// </summary>
    /// <param name="writes">True for a write, false for a read.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Call_PersonSignedInAgainBeforeTheHostRefusedTheToken_SaysThatTheSignInChanged(bool writes, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401);
        await using ConnectedIndex index = Sut(host);

        // Act
        Func<Task> act = writes
            ? () => index.Catalogs.CreateFolderAsync(s_workspace, "research", "Sources", cancellationToken)
            : () => index.Catalogs.SourcesAsync(s_workspace, "research", cancellationToken);

        // Assert
        IndexStorageException failure = (await Assert.That(act).ThrowsExactly<IndexStorageException>())!;
        await Assert.That(failure.Message).IsEqualTo("This request was started with the sign-in that was kept on this PC then, and a new sign-in has "
            + "replaced it since. This request was not sent as the new sign-in. Send it again to use the new sign-in.");
        await Assert.That(((failure.InnerException as HostUnavailableException)?.Reason, host.Requests.Count))
            .IsEqualTo(((HostUnavailableReason?)HostUnavailableReason.SignInChanged, 1));
        await Assert.That(failure.Reason).IsEqualTo(IndexStorageFailureReason.SignInChanged);
    }

    // A token source whose kept sign-in is another one by the time the host refuses the first token.
    private sealed class ReplacedSignIn : IHostAccessTokens
    {
        public ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken) => ValueTask.FromResult<HostAccess?>(new("token-one", "sign-in-one"));

        public ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken) =>
            throw new HostUnavailableException(HostUnavailableReason.SignInChanged);
    }
}
