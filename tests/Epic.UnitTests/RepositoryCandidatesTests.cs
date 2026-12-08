using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.UnitTests;

/// <summary>
/// Proves that repository candidates leave out what the workspace already holds, by pinned identity or by
/// address, and keep each connection's failure apart, against the in-memory checkout store.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-checkout-store")]
public sealed class RepositoryCandidatesTests
{
    private const string Organization = "https://github.com/energy";
    private static readonly Uri s_service = new("https://github.com");
    private static readonly Uri s_otherService = new("https://github.example.com");
    private static readonly Uri s_pricing = new("https://github.com/energy/pricing.git");
    private static readonly Uri s_billing = new("https://github.com/energy/billing.git");

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly InMemoryWorkspaceCheckoutStore _store = new();
    private readonly FakeProviderConnections _connections = new();
    private readonly FakeHostedRepositories _hosted = new();
    private readonly WorkspaceProviderConnection _endpoint;
    private readonly ProviderConnection _connection;
    private readonly RepositoryCandidates _candidates;

    /// <summary>
    /// Stores one workspace with a folder and one provider connection that it uses.
    /// </summary>
    public RepositoryCandidatesTests()
    {
        _store.AddWorkspace(_workspaceId, _organizationId, "lab", "Lab", OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab");
        _endpoint = _connections.Add(_workspaceId, "github", s_service);
        _connection = new(_endpoint.Id, _organizationId, RemoteProvider.GitHub, s_service);
        _store.LinkConnection(_workspaceId, _connection);
        _candidates = new RepositoryCandidates(_store, _connections, _hosted);
    }

    [Test]
    public async Task ListAsync_ProviderRepositoryPinnedInTheWorkspace_LeavesItOut()
    {
        // Arrange
        _store.AddRepository(Hosted(s_pricing, "42", _connection), _workspaceId, "pricing");
        _hosted.AddRepository(_endpoint.Id, Candidate("pricing", "42", s_pricing));
        _hosted.AddRepository(_endpoint.Id, Candidate("billing", "43", s_billing));

        // Act
        RepositoryCandidateList actual = await _candidates.ListAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories).IsEquivalentTo(new[]
        {
            new RepositoryCandidate(_endpoint.Id, "energy/billing", "billing", "github", Organization,
                $"{_endpoint.Id:N}:43"),
        });
        await Assert.That(actual.Errors).IsEmpty();
    }

    [Test]
    public async Task ListAsync_PinnedUnderANewAddress_LeavesItOutByIdentity()
    {
        // Arrange
        _store.AddRepository(Hosted(new Uri("https://github.com/energy/old-pricing.git"), "42", _connection), _workspaceId, "pricing");
        _hosted.AddRepository(_endpoint.Id, Candidate("pricing", "42", s_pricing));

        // Act
        RepositoryCandidateList actual = await _candidates.ListAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories).IsEmpty();
    }

    [Test]
    public async Task ListAsync_SameNativeIdPinnedThroughAnotherConnection_ListsIt()
    {
        // Arrange
        var other = new ProviderConnection(Guid.NewGuid(), _organizationId, RemoteProvider.GitHub, s_otherService);
        _store.AddRepository(Hosted(new Uri("https://github.example.com/energy/pricing.git"), "42", other), _workspaceId, "pricing");
        _hosted.AddRepository(_endpoint.Id, Candidate("pricing", "42", s_pricing));

        // Act
        RepositoryCandidateList actual = await _candidates.ListAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories.Select(row => row.Name)).IsEquivalentTo(new[] { "pricing" });
    }

    [Test]
    public async Task ListAsync_CloneOnlyRepositoryWithTheSameAddress_LeavesItOut()
    {
        // Arrange
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);
        repository.LinkRemote(s_pricing);
        _store.AddRepository(repository, _workspaceId, "pricing");
        _hosted.AddRepository(_endpoint.Id, Candidate("pricing", "42", s_pricing));
        _hosted.AddRepository(_endpoint.Id, Candidate("billing", "43", s_billing));

        // Act
        RepositoryCandidateList actual = await _candidates.ListAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories.Select(row => row.Name)).IsEquivalentTo(new[] { "billing" });
    }

    [Test]
    public async Task ListAsync_HostedRemoteWithoutIdentityAndTheSameAddress_ListsItForAdmissionByIdentity()
    {
        // Arrange
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.GitHub);
        repository.RestoreUnresolvedRemote(s_pricing, _connection.Id, "energy/pricing");
        _store.AddRepository(repository, _workspaceId, "pricing");
        _hosted.AddRepository(_endpoint.Id, Candidate("pricing", "42", s_pricing));

        // Act
        RepositoryCandidateList actual = await _candidates.ListAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories.Select(row => row.Name)).IsEquivalentTo(["pricing"]);
    }

    [Test]
    public async Task ListAsync_HostedRemoteWithAnotherIdentityAndTheSameAddress_ListsIt()
    {
        // Arrange
        _store.AddRepository(Hosted(s_pricing, "99", _connection), _workspaceId, "pricing");
        _hosted.AddRepository(_endpoint.Id, Candidate("pricing", "42", s_pricing));

        // Act
        RepositoryCandidateList actual = await _candidates.ListAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories.Select(row => row.Name)).IsEquivalentTo(new[] { "pricing" });
    }

    [Test]
    public async Task ListAsync_OneConnectionFails_ReportsItAndListsTheOthers()
    {
        // Arrange
        WorkspaceProviderConnection failing = _connections.Add(_workspaceId, "github", s_otherService);
        _hosted.FailList(failing.Id, WorkspaceProviderException.Unavailable("The provider did not answer."));
        _hosted.AddRepository(_endpoint.Id, Candidate("billing", "43", s_billing));

        // Act
        RepositoryCandidateList actual = await _candidates.ListAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(actual.Repositories.Select(row => row.Name)).IsEquivalentTo(new[] { "billing" });
        await Assert.That(actual.Errors).IsEquivalentTo(new[] { new RepositoryCandidateError(failing.Id, "The provider did not answer.") });
    }

    [Test]
    public async Task ListAsync_CandidatesOfSeveralConnections_OrdersThemByNameIgnoringCase()
    {
        // Arrange
        WorkspaceProviderConnection second = _connections.Add(_workspaceId, "github", s_otherService);
        _store.LinkConnection(_workspaceId, new(second.Id, _organizationId, RemoteProvider.GitHub, s_otherService));
        _hosted.AddRepository(_endpoint.Id, Candidate("gamma", "3", new Uri("https://github.com/energy/gamma.git")));
        _hosted.AddRepository(second.Id, Candidate("Alpha", "1", new Uri("https://github.example.com/energy/alpha.git")));
        _hosted.AddRepository(_endpoint.Id, Candidate("beta", "2", new Uri("https://github.com/energy/beta.git")));

        // Act
        RepositoryCandidateList actual = await _candidates.ListAsync(_workspaceId, CancellationToken.None);

        // Assert
        await Assert.That(string.Join(",", actual.Repositories.Select(row => row.Name))).IsEqualTo("Alpha,beta,gamma");
    }

    [Test]
    public async Task ListAsync_UnknownWorkspace_ThrowsWorkspaceSetupException()
    {
        // Arrange
        var unknown = Guid.NewGuid();

        // Act
        Func<Task> act = () => _candidates.ListAsync(unknown, CancellationToken.None);

        // Assert
        WorkspaceSetupException error = (await Assert.That(act).ThrowsExactly<WorkspaceSetupException>())!;
        await Assert.That(error.Message).IsEqualTo("This workspace is not available on this Epic host.");
    }

    private static ResolvedHostedRepository Candidate(string name, string nativeId, Uri cloneUrl) =>
        new(new ProviderRepositoryDto("github", Organization, nativeId), "energy/" + name, name, cloneUrl);

    private GitRepository Hosted(Uri address, string nativeId, ProviderConnection connection)
    {
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.GitHub);
        repository.LinkHostedRemote(address, connection, "energy/pricing", new RepositoryIdentity("github", Organization, nativeId));
        return repository;
    }
}
