using Epic.Configuration;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Settings;
using Epic.Connectors.GitHub;
using Epic.Infra.Sqlite;
using Epic.Reviews.Contracts.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Modules.Reviews;

/// <summary>
/// Registers the pull request providers Reviews can route to, one method per provider.
/// </summary>
/// <remarks>
/// A provider is added by adding a method here and calling it from the module. The router and the application
/// see providers only as <see cref="PullRequestProviderRegistration"/>, so nothing else changes.
/// </remarks>
internal static class PullRequestProviders
{
    private const string AdoKey = "ado";
    private const string GitHubKey = "github";
    private const string AdoTokenVariable = "EPIC_ADO_PAT";
    private const string GitHubTokenVariable = "EPIC_GITHUB_TOKEN";

    // The GitHub connector applies this to a whole operation, response body included.
    private static readonly TimeSpan s_gitHubOperationTimeout = TimeSpan.FromSeconds(100);

    /// <summary>
    /// Registers the Azure DevOps connector and its provider registration; Workspace owns settings discovery.
    /// </summary>
    /// <param name="services">The module service collection.</param>
    /// <param name="databasePath">The database file that holds the Azure DevOps settings.</param>
    internal static void AddAzureDevOpsProvider(this IServiceCollection services, string databasePath)
    {
        services.TryAddSingleton<IConfigurationStorage>(_ => new SqliteSettingsStorageService(databasePath));
        services.TryAddSingleton<IAdoSettingsService, AdoSettingsService>();
        services.TryAddSingleton(provider => AdoConnector.Create(
            async cancellationToken => (await provider.GetRequiredService<IAdoSettingsService>().GetSettingsAsync(cancellationToken)).OrganizationUrl,
            ReadAdoToken,
            $"Set {AdoTokenVariable} on the Epic host with Azure DevOps code and work item read access.",
            provider.GetService<TimeProvider>()));
        services.AddSingleton(provider =>
        {
            AdoConnector connector = provider.GetRequiredService<AdoConnector>();
            return new PullRequestProviderRegistration(AdoConnector.Supports, connector.PullRequests, connector.Comments);
        });
        services.TryAddKeyedSingleton<IRepositoryService>(AdoKey, (provider, _) => provider.GetRequiredService<AdoConnector>().Repositories);
    }

    /// <summary>
    /// Registers the GitHub connector, its HTTP client, and its pull request and issue provider registrations.
    /// </summary>
    /// <param name="services">The module service collection.</param>
    internal static void AddGitHubProvider(this IServiceCollection services)
    {
        services.TryAddKeyedSingleton<HttpClient>(GitHubKey, (_, _) => new(GitHubConnector.CreateHttpHandler())
        {
            Timeout = s_gitHubOperationTimeout
        });
        services.TryAddSingleton(provider => GitHubConnector.Create(
            provider.GetRequiredKeyedService<HttpClient>(GitHubKey),
            ReadGitHubToken,
            $"Set {GitHubTokenVariable} on the Epic host with repository access. Opening issues needs issue write access.",
            provider.GetService<TimeProvider>()));
        services.AddSingleton(provider =>
        {
            GitHubConnector connector = provider.GetRequiredService<GitHubConnector>();
            return new PullRequestProviderRegistration(GitHubConnector.Supports, connector.PullRequests, connector.Comments);
        });
        services.AddSingleton(provider =>
            new IssueProviderRegistration(GitHubConnector.Supports, provider.GetRequiredService<GitHubConnector>().Issues));
        services.TryAddKeyedSingleton<IRepositoryService>(GitHubKey, (provider, _) => provider.GetRequiredService<GitHubConnector>().Repositories);
    }

    // Tokens are read when a connector needs one, so a token set after startup is picked up.
    private static string? ReadAdoToken() => Environment.GetEnvironmentVariable(AdoTokenVariable);

    private static string? ReadGitHubToken() => Environment.GetEnvironmentVariable(GitHubTokenVariable);
}
