using Epic.Workspace;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Exercises checkout admission through the real <see cref="WorkspaceHostedCommitVerifier"/> and owned port doubles.
/// </summary>
[Trait("Requirement", "hosted-commit-verification")]
public sealed class WorkspaceHostedCommitVerifierTests
{
    private static readonly Guid s_workspace = new("10000000-0000-0000-0000-000000000010");
    private static readonly Guid s_repository = new("10000000-0000-0000-0000-000000000022");
    private static readonly Guid s_connection = new("10000000-0000-0000-0000-000000000033");
    private static readonly Guid s_otherConnection = new("10000000-0000-0000-0000-000000000044");
    private static readonly ProviderRepositoryDto s_identity = new("github", "https://github.com/team", "784");
    private static readonly HostedRepository s_pin = new(s_connection, "team/reviewed", s_identity);
    private static readonly Uri s_endpoint = new("https://github.com/");
    private const string Commit = "a123456789012345678901234567890123456789";
    private const string Path = "/checkouts/reviewed";

    /// <summary>
    /// An unresolved or ambiguous binding cannot select a provider connection.
    /// </summary>
    [Theory]
    [InlineData("unresolved")]
    [InlineData("unresolved mirror")]
    [InlineData("another connection")]
    [InlineData("another identity")]
    public async Task VerifyAsync_HostedBindingsDoNotIdentifyOneRepository_StopsBeforeConnectionLookup(string binding)
    {
        HostedRepository[] retained = binding switch
        {
            "unresolved" => [s_pin with { Identity = null }],
            "unresolved mirror" => [s_pin, s_pin with { RepositoryLocator = "team/mirror", Identity = null }],
            "another connection" => [s_pin, s_pin with { ConnectionId = s_otherConnection }],
            "another identity" => [s_pin, s_pin with { Identity = s_identity with { NativeRepositoryId = "976" } }],
            _ => throw new InvalidOperationException($"Unexpected binding case {binding}.")
        };
        var ports = new CheckoutPorts(retained, TestContext.Current.CancellationToken);

        HostedCommitVerification result = await ports.VerifyAsync();

        Assert.Equal(HostedCommitStatus.Unavailable, result.Status);
        Assert.Null(result.Source);
        Assert.Equal(["checkout"], ports.Calls);
    }

    /// <summary>
    /// A valid binding alone cannot authorize an origin or provider read without its connection.
    /// </summary>
    [Fact]
    public async Task VerifyAsync_ConnectionIsMissing_StopsBeforeReadingOrigin()
    {
        var ports = new CheckoutPorts([s_pin], TestContext.Current.CancellationToken) { Connection = null };

        HostedCommitVerification result = await ports.VerifyAsync();

        Assert.Equal(HostedCommitStatus.Unavailable, result.Status);
        Assert.Null(result.Source);
        Assert.Equal(["checkout", "connection"], ports.Calls);
    }

    /// <summary>
    /// A checkout without an origin cannot select a hosted repository.
    /// </summary>
    [Fact]
    public async Task VerifyAsync_OriginIsMissing_StopsBeforeProviderLookup()
    {
        var ports = new CheckoutPorts([s_pin], TestContext.Current.CancellationToken);

        HostedCommitVerification result = await ports.VerifyAsync();

        Assert.Equal(HostedCommitStatus.Unavailable, result.Status);
        Assert.Null(result.Source);
        Assert.Equal(["checkout", "connection", "origin"], ports.Calls);
    }

    private sealed class CheckoutPorts(IReadOnlyList<HostedRepository> remotes, CancellationToken expectedToken)
        : IWorkspaceHostedRemoteStore, IWorkspaceCheckoutOriginReader, IWorkspaceProviderConnections,
        IWorkspaceHostedRepositoryResolver, IWorkspaceHostedCommitReader
    {
        /// <summary>
        /// Supplies the provider connection visible to the workspace.
        /// </summary>
        internal WorkspaceProviderConnection? Connection { get; init; } = new(s_connection, s_workspace, "GitHub", s_endpoint);

        /// <summary>
        /// Records the reads that reach the checkout and connection boundaries.
        /// </summary>
        internal List<string> Calls { get; } = [];

        /// <summary>
        /// Verifies the pinned commit for the fixture checkout.
        /// </summary>
        internal Task<HostedCommitVerification> VerifyAsync() =>
            new WorkspaceHostedCommitVerifier(this, this, this, [this], this).VerifyAsync(s_workspace, s_repository, Commit, expectedToken);

        /// <summary>
        /// Returns the caller-scoped checkout snapshot.
        /// </summary>
        public HostedCheckoutSnapshot ReadCheckout(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
        {
            Assert.Equal((s_workspace, s_repository, expectedToken), (workspaceId, repositoryId, cancellationToken));
            Calls.Add("checkout");
            return new HostedCheckoutSnapshot(Path, "retained-state") { HostedRepositories = remotes };
        }

        /// <summary>
        /// Rejects mutation because verifying a commit is a read operation.
        /// </summary>
        public HostedBindOutcome TryBind(Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, Guid connectionId,
            HostedRemoteIdentity observed, CancellationToken cancellationToken) => throw Unexpected();

        /// <summary>
        /// Returns the absent origin of the fixture checkout.
        /// </summary>
        public Task<string?> ReadAsync(string checkoutPath, CancellationToken cancellationToken)
        {
            Assert.Equal((Path, expectedToken), (checkoutPath, cancellationToken));
            Calls.Add("origin");
            return Task.FromResult<string?>(null);
        }

        /// <summary>
        /// Finds the bound connection in the authorized workspace.
        /// </summary>
        public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken)
        {
            Assert.Equal((s_workspace, s_connection, expectedToken), (workspaceId, connectionId, cancellationToken));
            Calls.Add("connection");
            return Connection;
        }

        /// <summary>
        /// Rejects discovery because verification already has a retained connection identifier.
        /// </summary>
        public WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken) => throw Unexpected();

        /// <summary>
        /// Rejects creation because the verifier cannot grant provider access.
        /// </summary>
        public WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken) =>
            throw Unexpected();

        /// <summary>
        /// Rejects provider access for the early-exit cases this fixture exercises.
        /// </summary>
        public Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin,
            CancellationToken cancellationToken) => throw Unexpected();

        /// <summary>
        /// Rejects a commit lookup before the checkout establishes a hosted origin.
        /// </summary>
        public Task<Uri> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, string commit,
            CancellationToken cancellationToken) => throw Unexpected();

        private static InvalidOperationException Unexpected() => new("An unavailable checkout must stop before provider access or a write.");
    }
}
