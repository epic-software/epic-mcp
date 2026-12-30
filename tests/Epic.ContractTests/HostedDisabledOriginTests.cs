using System.Globalization;
using System.Net;
using System.Text;
using Epic.Workspace;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Verifies what commit verification and checkout binding make of an origin whose repository is disabled, through the
/// real reader over an in-memory GitHub: the identity is compared first, and no code of a disabled repository is read.
/// </summary>
public sealed class HostedDisabledOriginTests
{
    private const string Commit = "a123456789012345678901234567890123456789";
    private const string Origin = "https://github.com/Owner/ledger.git";
    private const string Find = "https://api.github.com/repos/Owner/ledger";
    private const string CommitRead = "https://api.github.com/repositories/42/git/commits/" + Commit;

    private static readonly Guid s_workspace = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid s_repository = Guid.Parse("60000000-0000-0000-0000-000000000006");
    private static readonly WorkspaceProviderConnection s_gitHub =
        new(Guid.Parse("30000000-0000-0000-0000-000000000003"), s_workspace, "GitHub", new("https://github.com"));
    private static readonly ProviderRepositoryDto s_pinned = new("github", "https://github.com/owner", "42");

    /// <summary>
    /// Reports another repository as a mismatch whether or not it is disabled, and leaves the pinned one unavailable when
    /// it is disabled, without the commit read that GitHub would refuse.
    /// </summary>
    [Test]
    [Arguments(42, false, HostedCommitStatus.Verified, new[] { Find, CommitRead })]
    [Arguments(42, true, HostedCommitStatus.Unavailable, new[] { Find })]
    [Arguments(43, false, HostedCommitStatus.IdentityMismatch, new[] { Find })]
    [Arguments(43, true, HostedCommitStatus.IdentityMismatch, new[] { Find })]
    public async Task VerifyAsync_OriginNamesARepository_ComparesTheIdentityBeforeItsState(int observedId, bool isDisabled,
        HostedCommitStatus expected, string[] expectedRequests, CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<string>();
        RecordingCredentialSource credentials = Credentials();
        using HostedTestServices services = GitHub(observedId, isDisabled, credentials, requests);
        var verifier = new WorkspaceHostedCommitVerifier(new FixedOrigin(), new PinnedCheckout(), new SingleConnection(),
            [services.Reader], services.Reader);

        // Act
        HostedCommitVerification result = await verifier.VerifyAsync(s_workspace, s_repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(expected);
        await Assert.That(requests).IsEquivalentTo(expectedRequests, CollectionOrdering.Matching);
        await Assert.That(credentials.Refusals).IsEmpty();
    }

    /// <summary>
    /// Binds no checkout to the expected repository while it is disabled, and says why.
    /// </summary>
    [Test]
    public async Task TryBindAsync_ExpectedRepositoryIsDisabled_FailsAsDisabledAndBindsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var requests = new List<string>();
        RecordingCredentialSource credentials = Credentials();
        using HostedTestServices services = GitHub(42, isDisabled: true, credentials, requests);
        var checkout = new PinnedCheckout();
        var binding = new WorkspaceHostedCheckoutBinding(new FixedOrigin(), checkout, [services.Reader]);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            binding.TryBindAsync(s_workspace, s_repository, s_gitHub, s_pinned, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That((failure!.Failure, failure.Reason))
            .IsEqualTo((WorkspaceProviderFailure.Unavailable, WorkspaceProviderUnavailableReason.RepositoryDisabled));
        await Assert.That(failure.Message).Contains("repository is disabled", StringComparison.Ordinal);
        await Assert.That(checkout.Bound).IsEmpty();
        await Assert.That(requests).IsEquivalentTo(new[] { Find }, CollectionOrdering.Matching);
        await Assert.That(credentials.Refusals).IsEmpty();
    }

    /// <summary>
    /// Answers that an origin does not match the expected repository, also when the other repository is disabled.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TryBindAsync_OriginNamesAnotherRepository_IsNoMatch(bool isDisabled, CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(43, isDisabled, Credentials(), []);
        var checkout = new PinnedCheckout();
        var binding = new WorkspaceHostedCheckoutBinding(new FixedOrigin(), checkout, [services.Reader]);

        // Act
        bool bound = await binding.TryBindAsync(s_workspace, s_repository, s_gitHub, s_pinned, cancellationToken);

        // Assert
        await Assert.That(bound).IsFalse();
        await Assert.That(checkout.Bound).IsEmpty();
    }

    /// <summary>
    /// Binds the checkout to the expected repository when it is not disabled.
    /// </summary>
    [Test]
    public async Task TryBindAsync_ExpectedRepositoryIsEnabled_BindsIt(CancellationToken cancellationToken)
    {
        // Arrange
        using HostedTestServices services = GitHub(42, isDisabled: false, Credentials(), []);
        var checkout = new PinnedCheckout();
        var binding = new WorkspaceHostedCheckoutBinding(new FixedOrigin(), checkout, [services.Reader]);

        // Act
        bool bound = await binding.TryBindAsync(s_workspace, s_repository, s_gitHub, s_pinned, cancellationToken);

        // Assert
        await Assert.That(bound).IsTrue();
        await Assert.That(checkout.Bound).IsEquivalentTo(new[] { s_pinned }, CollectionOrdering.Matching);
    }

    private static RecordingCredentialSource Credentials() =>
        new(ProviderCredential.PersonalToken("GitHub", ProviderGrant.Workspace, "origin-fixture"));

    /// <summary>
    /// Answers the find with the repository, and the commit read with the commit or, for a disabled repository, with a 403.
    /// </summary>
    private static HostedTestServices GitHub(int id, bool isDisabled, IProviderCredentials credentials, List<string> requests) =>
        new(new DesignerProviderTests.CallbackHandler(request =>
        {
            string address = request.RequestUri!.AbsoluteUri;
            requests.Add(address);
            string repository = "{\"id\":" + id.ToString(CultureInfo.InvariantCulture) + ",\"name\":\"ledger\",\"disabled\":"
                + (isDisabled ? "true" : "false") + ",\"owner\":{\"login\":\"Owner\"}}";
            (HttpStatusCode status, string body) = address == Find ? (HttpStatusCode.OK, repository)
                : isDisabled ? (HttpStatusCode.Forbidden, "{}")
                : (HttpStatusCode.OK, "{\"sha\":\"" + Commit + "\"}");
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }), credentials);

    private sealed class SingleConnection : IWorkspaceProviderConnectionReader
    {
        public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken) =>
            workspaceId == s_workspace && connectionId == s_gitHub.Id ? s_gitHub : null;
    }

    private sealed class FixedOrigin : IWorkspaceCheckoutOriginReader
    {
        public Task<string?> ReadAsync(string checkoutPath, CancellationToken cancellationToken) => Task.FromResult<string?>(Origin);
    }

    /// <summary>
    /// Holds one checkout that is pinned to the repository 42, and remembers what is bound to it.
    /// </summary>
    private sealed class PinnedCheckout : IWorkspaceHostedRemoteStore
    {
        internal List<ProviderRepositoryDto> Bound { get; } = [];

        public HostedCheckoutSnapshot? ReadCheckout(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
            new("/checkouts/ledger", "retained-state") { HostedRepositories = [new HostedRepository(s_gitHub.Id, "Owner/ledger", s_pinned)] };

        public HostedBindOutcome TryBind(Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, Guid connectionId,
            HostedRemoteIdentity observed, CancellationToken cancellationToken)
        {
            Bound.Add(observed.Identity);
            return HostedBindOutcome.Bound;
        }
    }
}
