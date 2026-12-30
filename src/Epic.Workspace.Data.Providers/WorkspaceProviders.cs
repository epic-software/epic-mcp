using Epic.Connectors.Ado.Rest.Transport;
using Epic.Connectors.GitHub.Transport;
using Epic.Providers.Http;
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
    /// <para>
    /// A host may supply its own <see cref="IWorkspaceHostedRepositories"/> or
    /// <see cref="IWorkspaceHostedCommitReader"/> registration.
    /// </para>
    /// <para>
    /// The adapters need four registrations that this method does not add: <see cref="GitHubTransport"/>,
    /// <see cref="AdoRestTransport"/>, <see cref="IProviderCredentials"/> and <see cref="TimeProvider"/>. The
    /// Workspace module adds them. They are resolved when an adapter is first used, so a missing one fails the
    /// first hosted read with an <see cref="InvalidOperationException"/> of the container and not this call.
    /// The work item provider needs the <see cref="AdoRestTransport"/>, <see cref="IProviderCredentials"/> and
    /// <see cref="TimeProvider"/> when it is resolved, before its first read.
    /// A registered <see cref="ILogger{TCategoryName}"/> is used when present.
    /// </para>
    /// <para>
    /// The method calls <see cref="AddHostedRepositoryReaders"/> and adds the work item provider, which reads
    /// through the Azure DevOps adapter. None of them needs the Azure DevOps SDK.
    /// </para>
    /// </remarks>
    /// <param name="services">The services of the host, to which the adapters are added.</param>
    public static void AddWorkspaceProviders(this IServiceCollection services)
    {
        services.AddHostedRepositoryReaders();
        services.AddSingleton<IWorkspaceWorkItemProvider>(provider =>
            new AdoWorkItemProvider(provider.GetRequiredKeyedService<HostedProviderHttp>(ProviderEndpoint.AzureDevOps)));
    }

    /// <summary>
    /// Registers only the hosted repository readers of GitHub and Azure DevOps with their interfaces: reads,
    /// lookup, discovery, commit verification and origin resolution. It registers no work item provider.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A host may supply its own <see cref="IWorkspaceHostedRepositories"/>,
    /// <see cref="IWorkspaceHostedRepositoryLookup"/>, <see cref="IWorkspaceHostedRepositoryDiscovery"/> or
    /// <see cref="IWorkspaceHostedCommitReader"/> registration before this call; it is kept.
    /// </para>
    /// <para>
    /// The readers need four registrations that this method does not add: <see cref="GitHubTransport"/>,
    /// <see cref="AdoRestTransport"/>, <see cref="IProviderCredentials"/> and <see cref="TimeProvider"/>.
    /// Each transport is resolved when a read of its provider is first used. A host that reads one provider
    /// only may leave the transport of the other out: a read of that other provider then fails with an
    /// <see cref="InvalidOperationException"/> of the container. A registered
    /// <see cref="ILogger{TCategoryName}"/> is used when present.
    /// </para>
    /// <para>
    /// Nothing this method registers needs the Azure DevOps SDK or the connector that holds it.
    /// </para>
    /// </remarks>
    /// <param name="services">The services of the host, to which the readers are added.</param>
    public static void AddHostedRepositoryReaders(this IServiceCollection services)
    {
        services.AddKeyedSingleton(ProviderEndpoint.GitHub, (provider, _) => new HostedProviderHttp(
            provider.GetRequiredService<GitHubTransport>(), provider.GetRequiredService<IProviderCredentials>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetService<ILogger<HostedProviderHttp>>()));
        services.AddKeyedSingleton(ProviderEndpoint.AzureDevOps, (provider, _) => new HostedProviderHttp(
            provider.GetRequiredService<AdoRestTransport>(), provider.GetRequiredService<IProviderCredentials>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetService<ILogger<HostedProviderHttp>>()));
        services.AddSingleton(provider => new HostedRepositoryReader(
            () => provider.GetRequiredKeyedService<HostedProviderHttp>(ProviderEndpoint.GitHub),
            () => provider.GetRequiredKeyedService<HostedProviderHttp>(ProviderEndpoint.AzureDevOps)));
        services.TryAddSingleton<IWorkspaceHostedRepositories>(provider => provider.GetRequiredService<HostedRepositoryReader>());
        services.TryAddSingleton<IWorkspaceHostedRepositoryLookup>(provider => provider.GetRequiredService<HostedRepositoryReader>());
        services.TryAddSingleton<IWorkspaceHostedRepositoryDiscovery>(provider => provider.GetRequiredService<HostedRepositoryReader>());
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
    /// An entry in the credential approvals is malformed or names an unsupported endpoint.
    /// The message names the variable and the position of the entry, never the value.
    /// </exception>
    public static void VerifyCredentialScopes(IServiceProvider services, ILogger? logger)
    {
        try
        {
            _ = services.GetRequiredService<IProviderCredentials>();
        }
        catch (ProviderCredentialScopeException error)
        {
            if (logger is not null)
            {
                CredentialScopesLog.Invalid(logger, error.Message);
            }

            throw;
        }
    }
}
