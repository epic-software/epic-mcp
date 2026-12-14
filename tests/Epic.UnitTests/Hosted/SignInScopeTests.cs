using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Testing;

namespace Epic.UnitTests.Hosted;

/// <summary>
/// Checks that an operation of several requests goes out as one person, also when somebody else signs in on this PC
/// while it runs.
/// </summary>
public sealed class SignInScopeTests
{
    private const int MaximumAnswerBytes = 1024;

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task Send_AnotherSignInDuringOneOperation_SendsNothingMoreAndReportsTheChange(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, "{}").Answer(200, "{}");
        var tokens = new ChangingSignIn("first", "second");
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(30));
        var sut = new HostConnection(ConnectedIndex.Settings, transport, tokens);

        // Act
        using var scope = SignInScope.Begin();
        await sut.WriteAsync(HttpMethod.Post, "/api/index/one", "{}"u8.ToArray(), MaximumAnswerBytes, cancellationToken);
        Func<Task> act = () => sut.WriteAsync(HttpMethod.Post, "/api/index/two", "{}"u8.ToArray(), MaximumAnswerBytes, cancellationToken);

        // Assert
        HostUnavailableException failure = (await Assert.That(act).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, failure.RequestMayHaveArrived)).IsEqualTo((HostUnavailableReason.SignInChanged, false));
        await Assert.That(host.Requests.Count).IsEqualTo(1);
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task Send_AnotherSignInBetweenTwoOperations_IsUsedByTheSecond(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, "{}").Answer(200, "{}");
        var tokens = new ChangingSignIn("first", "second");
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(30));
        var sut = new HostConnection(ConnectedIndex.Settings, transport, tokens);

        // Act
        using (SignInScope.Begin())
        {
            await sut.WriteAsync(HttpMethod.Post, "/api/index/one", "{}"u8.ToArray(), MaximumAnswerBytes, cancellationToken);
        }

        using (SignInScope.Begin())
        {
            await sut.WriteAsync(HttpMethod.Post, "/api/index/two", "{}"u8.ToArray(), MaximumAnswerBytes, cancellationToken);
        }

        // Assert
        await Assert.That(host.Requests.Count).IsEqualTo(2);
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task Require_UnnamedSignInWithAProvenRenewal_UsesTheRenewedAccess()
    {
        using var scope = SignInScope.Begin();
        SignInScope.CheckBoundIdentity(new HostAccess("before-any-request", null));
        var original = new HostAccess("original", null);
        var renewed = new HostAccess("renewed", null);
        SignInScope.Require(original);
        SignInScope.Require(new HostAccess(original.Token, null));

        SignInScope.RecordRenewal(original, renewed);
        SignInScope.Require(renewed);

        await Assert.That(() => SignInScope.Require(original)).ThrowsExactly<HostUnavailableException>();
    }

    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task Read_RetryAfterAnotherSignIn_StopsBeforeSecondAttempt(bool scoped, bool disconnected,
        CancellationToken cancellationToken)
    {
        ScriptedHost host = disconnected
            ? new ScriptedHost().Fail(new HttpRequestException("Connection reset."))
            : new ScriptedHost().Answer(503);
        host.Answer(200, "{}");
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(30));
        var connection = new HostConnection(ConnectedIndex.Settings, transport, new ChangingSignIn("first", "second"));
        using SignInScope? scope = scoped ? SignInScope.Begin() : null;

        Func<Task> read = () => connection.ReadAsync("/api/index/one", "application/json", MaximumAnswerBytes, cancellationToken);

        HostUnavailableException failure = (await Assert.That(read).ThrowsExactly<HostUnavailableException>())!;
        await Assert.That((failure.Reason, host.Requests.Count)).IsEqualTo((HostUnavailableReason.SignInChanged, 1));
    }

    // Gives the token of the next sign-in with every request, as when somebody signs in again after each.
    private sealed class ChangingSignIn(params string[] signIns) : IHostAccessTokens
    {
        private int _next;

        public ValueTask<HostAccess?> CurrentAsync(CancellationToken cancellationToken)
        {
            string signIn = signIns[Math.Min(_next++, signIns.Length - 1)];
            return ValueTask.FromResult<HostAccess?>(new HostAccess($"token-of-{signIn}", signIn));
        }

        public ValueTask<HostAccess?> RenewAsync(HostAccess refused, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No request of this test is refused.");
    }
}
