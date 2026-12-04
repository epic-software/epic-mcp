using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Exercises checkout admission and link validation through the real <see cref="WorkspaceHostedCommitVerifier"/> and owned port doubles.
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
    private static readonly WorkspaceProviderConnection s_gitHub = new(s_connection, s_workspace, "GitHub", new("https://github.com/"));
    private const string Commit = "a123456789012345678901234567890123456789";
    private const string Path = "/checkouts/reviewed";

    /// <summary>
    /// Names the retained bindings that cannot select one hosted repository.
    /// </summary>
    public enum BindingCase
    {
        /// <summary>
        /// The primary remote has no verified identity.
        /// </summary>
        Unresolved,

        /// <summary>
        /// A secondary remote has no verified identity.
        /// </summary>
        UnresolvedMirror,

        /// <summary>
        /// The selected remotes use different connections.
        /// </summary>
        DifferentConnection,

        /// <summary>
        /// The selected remotes identify different repositories.
        /// </summary>
        DifferentRepository
    }

    /// <summary>
    /// An unresolved or ambiguous binding cannot select a provider connection.
    /// </summary>
    [Test]
    [Arguments(BindingCase.Unresolved)]
    [Arguments(BindingCase.UnresolvedMirror)]
    [Arguments(BindingCase.DifferentConnection)]
    [Arguments(BindingCase.DifferentRepository)]
    public async Task VerifyAsync_HostedBindingsDoNotIdentifyOneRepository_StopsBeforeConnectionLookup(BindingCase binding)
    {
        HostedRepository[] retained = binding switch
        {
            BindingCase.Unresolved => [s_pin with { Identity = null }],
            BindingCase.UnresolvedMirror => [s_pin, s_pin with { RepositoryLocator = "team/mirror", Identity = null }],
            BindingCase.DifferentConnection => [s_pin, s_pin with { ConnectionId = s_otherConnection }],
            BindingCase.DifferentRepository => [s_pin, s_pin with { Identity = s_identity with { NativeRepositoryId = "976" } }],
            _ => throw new ArgumentOutOfRangeException(nameof(binding), binding, "The fixture cannot arrange this binding.")
        };
        var fixture = new Fixture(retained);

        HostedCommitVerification result = await fixture.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(fixture.Calls).IsEquivalentTo(["checkout"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Bad commit input stops verification before any checkout, connection or provider read.
    /// </summary>
    [Test]
    [Arguments("a123456")]
    [Arguments("z123456789012345678901234567890123456789")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_CommitIsNotAFullObjectId_RejectsBeforeCheckoutAccess(string commit)
    {
        var fixture = new Fixture([s_pin]);

        await Assert.That(() => fixture.VerifyAsync(commit)).ThrowsExactly<ArgumentException>().WithParameterName(nameof(commit));

        await Assert.That(fixture.Calls).IsEmpty();
    }

    /// <summary>
    /// Covers each provider failure so a new classification needs an explicit verification policy.
    /// </summary>
    public static WorkspaceProviderFailure[] ProviderFailures() => Enum.GetValues<WorkspaceProviderFailure>();

    /// <summary>
    /// A classified failure at the exact-commit port leaves hosted provenance unavailable.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(ProviderFailures))]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_CommitReaderReportsProviderFailure_LeavesSourceUnavailable(WorkspaceProviderFailure failure)
    {
        WorkspaceProviderException error = failure switch
        {
            WorkspaceProviderFailure.InvalidRequest => WorkspaceProviderException.Invalid("Unsupported endpoint."),
            WorkspaceProviderFailure.NotFound => WorkspaceProviderException.NotFound("Commit is hidden."),
            WorkspaceProviderFailure.Unavailable => WorkspaceProviderException.Unavailable("Connection is unavailable."),
            WorkspaceProviderFailure.InvalidMetadata => WorkspaceProviderException.InvalidMetadata("Commit metadata is incomplete."),
            _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "Define the provider failure for this case.")
        };
        Fixture fixture = ArrangeGitHubCommitFailure(error);

        HostedCommitVerification result = await fixture.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(fixture.Calls).IsEquivalentTo(["checkout", "connection", "origin", "resolve", "commit"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// An unexpected adapter failure propagates with its original identity.
    /// </summary>
    [Test]
    public async Task VerifyAsync_CommitReaderThrowsUnexpectedFailure_PreservesTheException()
    {
        var fault = new InvalidOperationException("Adapter encountered an unexpected state.");
        Fixture fixture = ArrangeGitHubCommitFailure(fault);

        InvalidOperationException error = (await Assert.That(() => fixture.VerifyAsync()).ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(error).IsSameReferenceAs(fault);
        await Assert.That(fixture.Calls).IsEquivalentTo(["checkout", "connection", "origin", "resolve", "commit"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A valid binding alone cannot authorize an origin or provider read without its connection.
    /// </summary>
    [Test]
    public async Task VerifyAsync_ConnectionIsMissing_StopsBeforeReadingOrigin()
    {
        var fixture = new Fixture([s_pin]) { Connection = null };

        HostedCommitVerification result = await fixture.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(fixture.Calls).IsEquivalentTo(["checkout", "connection"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A checkout without an origin cannot select a hosted repository.
    /// </summary>
    [Test]
    public async Task VerifyAsync_OriginIsMissing_StopsBeforeProviderLookup()
    {
        var fixture = new Fixture([s_pin]);

        HostedCommitVerification result = await fixture.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(fixture.Calls).IsEquivalentTo(["checkout", "connection", "origin"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Browser metadata supplies a link only when its normalized endpoint and repository belong to the verified service.
    /// </summary>
    [Test]
    [Arguments("https://northwind.visualstudio.com/", "https://dev.azure.com/northwind/Sales/_git/Billing", true)]
    [Arguments("https://dev.azure.com/northwind", "https://dev.azure.com/northwind-east/Sales/_git/Billing", false)]
    [Arguments("northwind/", "https://dev.azure.com/northwind/Sales/_git/Billing", false)]
    [Arguments("https://unsupported.example/", "https://dev.azure.com/northwind/Sales/_git/Billing", false)]
    [Arguments("https://dev.azure.com/another", "https://dev.azure.com/another/Sales/_git/Billing", false)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_BrowserMetadata_UsesTheVerifiedProviderScope(string browserService, string browserRepository, bool keepLink)
    {
        var endpoint = new Uri("https://dev.azure.com/northwind");
        var canonicalEndpoint = new Uri("https://dev.azure.com/northwind/");
        var canonicalEndpoints = new Dictionary<Uri, Uri>
        {
            [endpoint] = canonicalEndpoint,
            [new Uri("https://northwind.visualstudio.com/")] = canonicalEndpoint,
            [new Uri("https://dev.azure.com/another")] = new("https://dev.azure.com/another/")
        };
        var identity = new ProviderRepositoryDto("ado", "https://dev.azure.com/northwind", "10000000-0000-0000-0000-000000000055");
        var repositoryUrl = new Uri(browserRepository);
        var observed = new HostedRemoteIdentity(identity, "Sales/Billing", new Uri("https://dev.azure.com/northwind/Sales/_git/Billing"))
        {
            BrowserAddress = new HostedRepositoryBrowserAddress(new Uri(browserService, UriKind.RelativeOrAbsolute), repositoryUrl, Alias: null)
        };
        var candidate = new Uri(browserRepository + "/commit/" + Commit);
        var fixture = new Fixture([new HostedRepository(s_connection, "Sales/Billing", identity)])
        {
            Connection = new WorkspaceProviderConnection(s_connection, s_workspace, "AzureDevOps", endpoint),
            Normalize = address => canonicalEndpoints.TryGetValue(address, out Uri? canonical)
                ? canonical
                : throw WorkspaceProviderException.Invalid("Unsupported endpoint."),
            Origin = "https://dev.azure.com/northwind/Sales/_git/Billing",
            Observed = observed,
            Match = new HostedCommitMatch(candidate)
        };

        HostedCommitVerification result = await fixture.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Verified);
        await Assert.That(result.Source).IsEqualTo(new VerifiedHostedCommit(identity, canonicalEndpoint, Commit, keepLink ? candidate : null));
        await Assert.That(fixture.Calls).IsEquivalentTo(["checkout", "connection", "origin", "resolve", "commit", "origin", "checkout"], CollectionOrdering.Matching);
    }

    private static Fixture ArrangeGitHubCommitFailure(Exception fault)
    {
        const string origin = "https://github.com/team/reviewed.git";
        return new Fixture([s_pin])
        {
            Origin = origin,
            Observed = new HostedRemoteIdentity(s_identity, "team/reviewed", new Uri(origin)),
            CommitFailure = fault
        };
    }

    private sealed class Fixture(IReadOnlyList<HostedRepository> remotes)
    {
        private readonly CancellationToken _token = TestContext.Current!.Execution.CancellationToken;

        /// <summary>
        /// Provides the connection visible to the caller.
        /// </summary>
        internal WorkspaceProviderConnection? Connection { get; init; } = s_gitHub;

        /// <summary>
        /// Supplies the provider's canonical endpoint in cases with equivalent URI spellings.
        /// </summary>
        internal Func<Uri, Uri> Normalize { get; init; } = static endpoint => endpoint;

        private WorkspaceProviderConnection? CanonicalConnection => Connection is { } connection
            ? connection with { ServiceUrl = Normalize(connection.ServiceUrl) }
            : null;

        /// <summary>
        /// Provides the checkout's observed Git origin.
        /// </summary>
        internal string? Origin { get; init; }

        /// <summary>
        /// Provides the repository evidence returned by the controlled resolver.
        /// </summary>
        internal HostedRemoteIdentity? Observed { get; init; }

        /// <summary>
        /// Provides the exact-commit confirmation returned by the controlled reader.
        /// </summary>
        internal HostedCommitMatch? Match { get; init; }

        /// <summary>
        /// Supplies a controlled reader failure in place of a commit match.
        /// </summary>
        internal Exception? CommitFailure { get; init; }

        /// <summary>
        /// Records the reads that cross port boundaries in dispatch order.
        /// </summary>
        internal List<string> Calls { get; } = [];

        /// <summary>
        /// Invokes verification through separate checkout, connection, origin and provider doubles.
        /// </summary>
        internal Task<HostedCommitVerification> VerifyAsync(string commit = Commit)
        {
            var provider = new Provider(this);
            var verifier = new WorkspaceHostedCommitVerifier(new OriginReader(this), new CheckoutStore(this, remotes),
                new ConnectionLookup(this), [provider], provider);
            return verifier.VerifyAsync(s_workspace, s_repository, commit, _token);
        }

        private sealed class CheckoutStore(Fixture fixture, IReadOnlyList<HostedRepository> remotes) : IWorkspaceHostedRemoteStore
        {
            /// <summary>
            /// Returns the caller-scoped snapshot of the arranged hosted bindings.
            /// </summary>
            public HostedCheckoutSnapshot ReadCheckout(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
            {
                if ((workspaceId, repositoryId, cancellationToken) != (s_workspace, s_repository, fixture._token))
                {
                    throw Unexpected();
                }

                fixture.Calls.Add("checkout");
                return new HostedCheckoutSnapshot(Path, "retained-state") { HostedRepositories = remotes };
            }

            /// <summary>
            /// Fails if verification attempts to change the hosted binding.
            /// </summary>
            public HostedBindOutcome TryBind(Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, Guid connectionId,
                HostedRemoteIdentity observed, CancellationToken cancellationToken) => throw Unexpected();
        }

        private sealed class ConnectionLookup(Fixture fixture) : IWorkspaceProviderConnections
        {
            /// <summary>
            /// Finds the bound connection in the authorized workspace.
            /// </summary>
            public WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken)
            {
                if ((workspaceId, connectionId, cancellationToken) != (s_workspace, s_connection, fixture._token))
                {
                    throw Unexpected();
                }

                fixture.Calls.Add("connection");
                return fixture.Connection;
            }

            /// <summary>
            /// Fails if verification searches beyond the bound connection.
            /// </summary>
            public WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken) => throw Unexpected();

            /// <summary>
            /// Fails if verification attempts to grant provider access.
            /// </summary>
            public WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken) =>
                throw Unexpected();
        }

        private sealed class OriginReader(Fixture fixture) : IWorkspaceCheckoutOriginReader
        {
            /// <summary>
            /// Supplies the configured origin of the expected checkout path.
            /// </summary>
            public Task<string?> ReadAsync(string checkoutPath, CancellationToken cancellationToken)
            {
                if ((checkoutPath, cancellationToken) != (Path, fixture._token))
                {
                    throw Unexpected();
                }

                fixture.Calls.Add("origin");
                return Task.FromResult(fixture.Origin);
            }
        }

        private sealed class Provider(Fixture fixture) : IWorkspaceHostedRepositoryResolver, IWorkspaceHostedCommitReader
        {
            /// <inheritdoc />
            public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => provider == fixture.Connection?.Provider
                ? fixture.Normalize(serviceUrl)
                : throw Unexpected();

            /// <summary>
            /// Confirms the arranged repository for the exact connection and origin.
            /// </summary>
            public Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin,
                CancellationToken cancellationToken)
            {
                if ((connection, origin, cancellationToken) != (fixture.CanonicalConnection, fixture.Origin, fixture._token))
                {
                    throw Unexpected();
                }

                fixture.Calls.Add("resolve");
                return Task.FromResult<HostedRemoteIdentity?>(fixture.Observed ?? throw Unexpected());
            }

            /// <summary>
            /// Confirms only the requested full commit in the observed repository.
            /// </summary>
            public Task<HostedCommitMatch?> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, GitObjectId commit,
                CancellationToken cancellationToken)
            {
                HostedRemoteIdentity observed = fixture.Observed ?? throw Unexpected();
                if ((connection, nativeRepositoryId, commit.Value, cancellationToken) != (fixture.CanonicalConnection, observed.Identity.NativeRepositoryId, Commit, fixture._token))
                {
                    throw Unexpected();
                }

                fixture.Calls.Add("commit");
                return fixture.CommitFailure is { } error
                    ? Task.FromException<HostedCommitMatch?>(error)
                    : Task.FromResult<HostedCommitMatch?>(fixture.Match ?? throw Unexpected());
            }
        }

        private static InvalidOperationException Unexpected() => new("The arranged checkout must not reach this provider operation or a write.");
    }
}
