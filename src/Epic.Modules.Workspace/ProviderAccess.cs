using Epic.Configuration;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Rest.Transport;
using Epic.Connectors.Ado.Settings;
using Epic.Connectors.Ado.Transport;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.Transport;
using Epic.Infra.Sqlite;
using Epic.Providers.Http;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Providers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Modules.Workspace;

/// <summary>
/// Composes the only outbound pipeline for each provider and supplies its adapters to other modules.
/// </summary>
internal static class ProviderAccess
{
    private const string GitHub = "github";
    private const string Ado = "ado";

    /// <summary>
    /// Registers both providers once so all features share connection pooling and replay policy.
    /// </summary>
    internal static void AddProviderAccess(this IServiceCollection services, string databasePath)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IProviderCredentials, ProviderCredentials>();
        AddPipeline(services, ProviderEndpoint.GitHub, GitHubTransport.CreatePrimaryHandler);
        AddPipeline(services, ProviderEndpoint.AzureDevOps, AdoRestTransport.CreatePrimaryHandler);
        services.TryAddSingleton(provider => new GitHubTransport(
            provider.GetRequiredKeyedService<ProviderPipeline>(ProviderEndpoint.GitHub), provider.GetRequiredService<TimeProvider>()));

        // One raw transport on the Azure DevOps pipeline serves the hosted reads. The SDK transport is built on
        // it and not on the pipeline, so raw reads and SDK requests share the one pipeline and its clock.
        services.TryAddSingleton(provider => new AdoRestTransport(
            provider.GetRequiredKeyedService<ProviderPipeline>(ProviderEndpoint.AzureDevOps), provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(provider => new AdoTransport(provider.GetRequiredService<AdoRestTransport>()));

        services.TryAddSingleton<IConfigurationStorage>(_ => new SqliteSettingsStorageService(databasePath));
        services.TryAddSingleton<IAdoSettingsService, AdoSettingsService>();
        services.AddSingleton<IConfigurationOwner>(provider => new AdoSettingsPageService(provider.GetRequiredService<IAdoSettingsService>(),
            () => provider.GetRequiredService<IProviderCredentials>().IsConfigured("AzureDevOps")));

        services.TryAddSingleton(provider => AdoConnector.Create(
            async cancellationToken => (await provider.GetRequiredService<IAdoSettingsService>()
                .GetSettingsAsync(cancellationToken).ConfigureAwait(false)).OrganizationUrl,
            provider.GetRequiredService<AdoTransport>(), provider.GetRequiredService<IProviderCredentials>(),
            clock: provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(provider => GitHubConnector.Create(provider.GetRequiredService<GitHubTransport>(),
            provider.GetRequiredService<IProviderCredentials>(), clock: provider.GetRequiredService<TimeProvider>()));

        services.AddSingleton(provider => new PullRequestProviderRegistration(AdoConnector.Supports, () =>
        {
            AdoConnector connector = provider.GetRequiredService<AdoConnector>();
            return (connector.PullRequests, connector.Comments);
        }, () => (IPullRequestHeadReader)provider.GetRequiredService<AdoConnector>().PullRequests));
        services.AddSingleton(provider => new PullRequestProviderRegistration(GitHubConnector.Supports, () =>
        {
            GitHubConnector connector = provider.GetRequiredService<GitHubConnector>();
            return (connector.PullRequests, connector.Comments);
        }, () => (IPullRequestHeadReader)provider.GetRequiredService<GitHubConnector>().PullRequests));
        services.AddSingleton(provider =>
            new IssueProviderRegistration(GitHubConnector.Supports, () => provider.GetRequiredService<GitHubConnector>().Issues));
        services.TryAddSingleton<ReviewProviderAccess>();
        services.TryAddKeyedSingleton<IRepositoryService>(Ado, (provider, _) => provider.GetRequiredService<AdoConnector>().Repositories);
        services.TryAddKeyedSingleton<IRepositoryService>(GitHub, (provider, _) => provider.GetRequiredService<GitHubConnector>().Repositories);
        services.TryAddSingleton<IWorkItemReportService>(provider => provider.GetRequiredService<AdoConnector>().WorkItems);
        services.AddWorkspaceProviders();
    }

    private static void AddPipeline(IServiceCollection services, ProviderEndpoint endpoint, Func<HttpMessageHandler> createPrimary)
    {
        services.TryAddKeyedSingleton(endpoint, (_, _) => createPrimary);
        services.TryAddKeyedSingleton(endpoint, (provider, _) => new ProviderPipeline(endpoint,
            provider.GetRequiredKeyedService<Func<HttpMessageHandler>>(endpoint)(), provider.GetRequiredService<TimeProvider>()));
    }
}
