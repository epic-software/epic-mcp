using Epic.Mcp;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Epic.CompositionHost;

/// <summary>
/// Supplies a controlled hosted commit observation to the published fixture host without adding a shipped configuration hook.
/// </summary>
internal sealed class HostedFlagSourceModule : IMcpModule
{
    /// <summary>
    /// Names this fixture's contribution to startup diagnostics.
    /// </summary>
    public string Id => "hosted-flag-source-fixture";

    /// <summary>
    /// Leaves tool and resource registration to the production modules.
    /// </summary>
    public IReadOnlyCollection<McpFeature> Features => [];

    /// <summary>
    /// Relies on the Reviews module for Flag permissions.
    /// </summary>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [];

    /// <summary>
    /// Replaces the hosted verifier at its owning port so the fixture process has deterministic evidence.
    /// </summary>
    public void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<IWorkspaceHostedCommitVerifier, VerifiedCommitFixture>();

    /// <summary>
    /// Leaves the production MCP tool registrations in place.
    /// </summary>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
    }

    /// <summary>
    /// Observes startup cancellation without accessing a provider.
    /// </summary>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }

    private sealed class VerifiedCommitFixture : IWorkspaceHostedCommitVerifier
    {
        private static readonly Guid s_workspace = new("10000000-0000-0000-0000-000000000010");
        private static readonly Guid s_repository = new("10000000-0000-0000-0000-000000000001");
        private const string Commit = "a123456789012345678901234567890123456789";

        /// <summary>
        /// Confirms only the configured fixture checkout and SHA that the registration test supplies.
        /// </summary>
        public Task<HostedCommitVerification> VerifyAsync(Guid workspaceId, Guid repositoryId, string commit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((workspaceId, repositoryId, commit) != (s_workspace, s_repository, Commit))
            {
                throw new InvalidOperationException("The fixture received an unexpected workspace, repository or commit.");
            }

            return Task.FromResult(HostedCommitVerification.Verified(new(new("github", "https://github.com/fixture-owner", "784"),
                new("https://github.com/"), Commit, new("https://github.com/fixture-owner/queue/commit/" + Commit))));
        }
    }
}
