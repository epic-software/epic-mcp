using Epic.Connectors.GitHub;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Registers the adapters that read hosted repositories and work items through a workspace's provider
/// connections, and checks the operator's credential approvals.
/// </summary>
public static class WorkspaceProviders
{
    /// <summary>
    /// Registers hosted repository reads, origin resolution, commit verification and work items under the host's credential policy.
    /// </summary>
    /// <remarks>
    /// The scoped approvals in <c>EPIC_PROVIDER_CREDENTIAL_SCOPES</c> are read on first use so configuration errors surface in
    /// <see cref="VerifyCredentialScopes"/>. A host may supply its own <see cref="IWorkspaceHostedRepositories"/> or
    /// <see cref="IWorkspaceHostedCommitReader"/> registration.
    /// </remarks>
    public static void AddWorkspaceProviders(this IServiceCollection services)
    {
        services.AddSingleton(_ => new ProviderCredentialScopes(Environment.GetEnvironmentVariable(ProviderCredentialScopes.Variable),
            Environment.GetEnvironmentVariable));
        services.AddSingleton(provider => new HostedRepositoryReader(CreateProviderClient(),
            provider.GetRequiredService<ProviderCredentialScopes>(), provider.GetService<ILogger<HostedRepositoryReader>>()));
        services.AddSingleton(provider => new HostedProviderHttp(CreateProviderClient(),
            provider.GetRequiredService<ProviderCredentialScopes>(), provider.GetService<ILogger<HostedProviderHttp>>()));
        services.AddSingleton<IWorkspaceWorkItemProvider, AdoWorkItemProvider>();
        services.TryAddSingleton<IWorkspaceHostedRepositories>(provider => provider.GetRequiredService<HostedRepositoryReader>());
        services.TryAddSingleton<IWorkspaceHostedCommitReader>(provider => provider.GetRequiredService<HostedRepositoryReader>());
        // The checkout binding asks every resolver for the provider identity of a checkout's origin.
        services.AddSingleton<IWorkspaceHostedRepositoryResolver>(provider => provider.GetRequiredService<HostedRepositoryReader>());
    }

    /// <summary>
    /// Reads the operator's credential approvals, so a mistake stops the host with a log entry that names the variable.
    /// </summary>
    /// <param name="services">The built services of the host.</param>
    /// <param name="logger">Receives the recovery text, or null to log nothing.</param>
    /// <exception cref="InvalidOperationException">
    /// An entry of <c>EPIC_PROVIDER_CREDENTIAL_SCOPES</c> is malformed or names an unsupported endpoint.
    /// The message names the variable and the position of the entry, never the value.
    /// </exception>
    public static void VerifyCredentialScopes(IServiceProvider services, ILogger? logger)
    {
        try
        {
            _ = services.GetRequiredService<ProviderCredentialScopes>();
        }
        catch (InvalidOperationException error)
        {
            if (logger is not null)
            {
                CredentialScopesLog.Invalid(logger, error.Message);
            }

            throw;
        }
    }

    // One handler policy for every provider client: no redirects, no cookies, renewed connections.
    private static HttpClient CreateProviderClient() => new(GitHubConnector.CreateHttpHandler());
}
