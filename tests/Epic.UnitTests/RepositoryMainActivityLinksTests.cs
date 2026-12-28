using Epic.Workspace;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Exercises the separate admission, enrichment and checkout revalidation windows without wall-clock sleeps.
/// </summary>
public sealed class RepositoryMainActivityLinksTests
{
    private const string Commit = "a123456789012345678901234567890123456789";
    private const string BaseRef = "origin/main";
    private static readonly Guid s_workspace = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid s_repository = new("10000000-0000-0000-0000-000000000002");
    private static readonly Guid s_connection = new("10000000-0000-0000-0000-000000000003");
    private static readonly Uri s_service = new("https://github.com/");
    private static readonly ProviderRepositoryDto s_identity = new("github", "https://github.com/owner", "42");
    private static readonly Uri s_commitUrl = new("https://github.com/owner/api/commit/" + Commit);

    /// <summary>
    /// A slow origin check leaves time to retain a partial result and recheck the checkout. An expired
    /// recheck still suppresses the provider links, since their repository can no longer be verified.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReadAsync_SlowAdmission_ReservesTimeForPartialResultAndCheckoutRecheck(bool recheckExpires,
        CancellationToken cancellationToken)
    {
        var clock = new FakeTimeProvider();
        var scenario = new Fixture(clock, recheckExpires);
        var activity = new RepositoryMainActivityLinks(scenario, scenario, scenario, scenario, scenario, clock);

        RepositoryActivityLinksRead result = await activity.ReadAsync(s_workspace, s_repository, BaseRef, Commit, cancellationToken);

        await Assert.That(scenario.OriginReads).IsEqualTo(2);
        await Assert.That(result.Incomplete).IsTrue();
        if (recheckExpires)
        {
            await Assert.That(result.Links).IsEmpty();
        }
        else
        {
            await Assert.That(result.Links[Commit].CommitUrl).IsEqualTo(s_commitUrl);
        }
    }

    private sealed class Fixture(FakeTimeProvider clock, bool recheckExpires) : IWorkspaceHostedCheckoutReader, IWorkspaceCheckoutOriginReader,
        IRepositoryHistoryReader, IWorkspaceProviderConnectionReader, IRepositoryActivityLinks
    {
        private const string Checkout = "checkout";
        private const string Origin = "https://github.com/owner/api.git";

        internal int OriginReads { get; private set; }

        public HostedCheckoutSnapshot ReadCheckout(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
            new(Checkout, "unchanged") { HostedRepositories = [new(s_connection, "owner/api", s_identity)] };

        public Task<string?> ReadAsync(string checkoutPath, CancellationToken cancellationToken)
        {
            OriginReads++;
            clock.Advance(TimeSpan.FromSeconds(OriginReads == 2 && recheckExpires ? 11 : 8));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<string?>(Origin);
        }

        public Task<RepositoryBranchHistory> MainActivityAsync(string checkout, CancellationToken cancellationToken) =>
            Task.FromResult(new RepositoryBranchHistory(BaseRef, "main", [new(Commit, Commit[..7], "Change", "Author", "")]));

        public WorkspaceProviderConnection Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken) =>
            new(s_connection, s_workspace, "GitHub", s_service);

        public Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin, CancellationToken cancellationToken)
        {
            clock.Advance(TimeSpan.FromSeconds(8));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<HostedRemoteIdentity?>(new(s_identity, "owner/api", new Uri(Origin)));
        }

        public Task<RepositoryActivityLinksRead> ResolveAsync(WorkspaceProviderConnection connection, HostedRemoteIdentity repository,
            string branch, IReadOnlyList<GitObjectId> commits, CancellationToken cancellationToken)
        {
            clock.Advance(TimeSpan.FromSeconds(12));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new RepositoryActivityLinksRead(new Dictionary<string, RepositoryActivityLink>(StringComparer.Ordinal)
            {
                [Commit] = new(s_commitUrl, null, null)
            }, Incomplete: true));
        }
    }
}
