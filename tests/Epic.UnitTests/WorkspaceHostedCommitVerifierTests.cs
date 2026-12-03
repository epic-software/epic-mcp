using Epic.Workspace;
using Epic.Workspace.Contracts;
using TUnit.Mocks.Arguments;

namespace Epic.UnitTests;

/// <summary>
/// Exercises checkout admission through the real <see cref="WorkspaceHostedCommitVerifier"/> and owned port doubles.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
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

    private readonly IWorkspaceHostedRemoteStoreMock _remotes = IWorkspaceHostedRemoteStore.Mock();
    private readonly IWorkspaceProviderConnectionsMock _connections = IWorkspaceProviderConnections.Mock();
    private readonly IWorkspaceCheckoutOriginReaderMock _origins = IWorkspaceCheckoutOriginReader.Mock();
    private readonly IWorkspaceHostedRepositoryResolverMock _resolver = IWorkspaceHostedRepositoryResolver.Mock();
    private readonly IWorkspaceHostedCommitReaderMock _commits = IWorkspaceHostedCommitReader.Mock();
    private WorkspaceHostedCommitVerifier Sut => new(_origins, _remotes, _connections, [_resolver], _commits);

    /// <summary>
    /// An unresolved or ambiguous binding cannot select a provider connection.
    /// </summary>
    [Test]
    [Arguments("unresolved")]
    [Arguments("unresolved mirror")]
    [Arguments("another connection")]
    [Arguments("another identity")]
    public async Task VerifyAsync_HostedBindingsDoNotIdentifyOneRepository_StopsBeforeConnectionLookup(string binding, CancellationToken cancellationToken)
    {
        // Arrange
        HostedRepository[] retained = binding switch
        {
            "unresolved" => [s_pin with { Identity = null }],
            "unresolved mirror" => [s_pin, s_pin with { RepositoryLocator = "team/mirror", Identity = null }],
            "another connection" => [s_pin, s_pin with { ConnectionId = s_otherConnection }],
            "another identity" => [s_pin, s_pin with { Identity = s_identity with { NativeRepositoryId = "976" } }],
            _ => throw new InvalidOperationException($"Unexpected binding case {binding}.")
        };
        _remotes.ReadCheckout(s_workspace, s_repository, cancellationToken).Returns(new HostedCheckoutSnapshot(Path, "retained-state") { HostedRepositories = retained });

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(s_workspace, s_repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        _remotes.ReadCheckout(s_workspace, s_repository, cancellationToken).WasCalled(Times.Once);
        _connections.Find(Arg.AnyArgs()).WasNeverCalled();
    }

    /// <summary>
    /// A valid binding alone cannot authorize an origin or provider read without its connection.
    /// </summary>
    [Test]
    public async Task VerifyAsync_ConnectionIsMissing_StopsBeforeReadingOrigin(CancellationToken cancellationToken)
    {
        // Arrange
        _remotes.ReadCheckout(s_workspace, s_repository, cancellationToken).Returns(new HostedCheckoutSnapshot(Path, "retained-state") { HostedRepositories = [s_pin] });
        _connections.Find(s_workspace, s_connection, cancellationToken).Returns((WorkspaceProviderConnection?)null);

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(s_workspace, s_repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        _connections.Find(s_workspace, s_connection, cancellationToken).WasCalled(Times.Once);
        _origins.ReadAsync(Arg.AnyArgs()).WasNeverCalled();
    }

    /// <summary>
    /// A checkout without an origin cannot select a hosted repository.
    /// </summary>
    [Test]
    public async Task VerifyAsync_OriginIsMissing_StopsBeforeProviderLookup(CancellationToken cancellationToken)
    {
        // Arrange
        _remotes.ReadCheckout(s_workspace, s_repository, cancellationToken).Returns(new HostedCheckoutSnapshot(Path, "retained-state") { HostedRepositories = [s_pin] });
        _connections.Find(s_workspace, s_connection, cancellationToken).Returns(new WorkspaceProviderConnection(s_connection, s_workspace, "GitHub", s_endpoint));
        _origins.ReadAsync(Path, cancellationToken).Returns((string?)null);

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(s_workspace, s_repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        _origins.ReadAsync(Path, cancellationToken).WasCalled(Times.Once);
        _resolver.ResolveOriginAsync(Arg.AnyArgs()).WasNeverCalled();
        _commits.VerifyCommitAsync(Arg.AnyArgs()).WasNeverCalled();
    }
}
