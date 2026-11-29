using System.Net.Http.Headers;
using System.Text;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.Logging;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Limits each host credential to provider endpoints explicitly approved for a workspace by the operator.
/// </summary>
/// <param name="configuredScopes">
/// The value of <see cref="Variable"/>: comma-separated <c>workspace-id=endpoint</c> entries, or null or
/// empty to approve nothing.
/// </param>
/// <param name="readToken">Reads a host credential by the name of its environment variable.</param>
/// <exception cref="InvalidOperationException">
/// An entry is malformed or names an unsupported endpoint. The message names the variable and the position
/// of the entry, and never repeats the value.
/// </exception>
internal sealed class ProviderCredentialScopes(string? configuredScopes, Func<string, string?> readToken)
{
    /// <summary>
    /// The environment variable in which the operator approves endpoints for workspaces.
    /// </summary>
    internal const string Variable = "EPIC_PROVIDER_CREDENTIAL_SCOPES";

    /// <summary>
    /// Supplies credentials for an approved connection. All other requests use public access.
    /// </summary>
    internal AuthenticationHeaderValue? For(WorkspaceProviderConnection connection)
    {
        string scope = $"{connection.WorkspaceId:D}={connection.ServiceUrl.AbsoluteUri.TrimEnd('/')}";
        if (!_approved.Contains(scope))
        {
            return null;
        }

        // A provider without a known credential gets public access and never another provider's token.
        bool isGitHub = connection.Provider == "GitHub";
        string? variable = connection.Provider switch
        {
            "GitHub" => "EPIC_GITHUB_TOKEN",
            "AzureDevOps" => "EPIC_ADO_PAT",
            _ => null
        };
        string? token = variable is null ? null : readToken(variable);
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        if (token.Any(char.IsControl))
        {
            throw WorkspaceProviderException.Unavailable("The approved provider credential is invalid.");
        }

        return isGitHub ? new("Bearer", token) : new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + token)));
    }

    private readonly HashSet<string> _approved = Parse(configuredScopes);

    private static HashSet<string> Parse(string? value)
    {
        var scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] items = (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int index = 0; index < items.Length; index++)
        {
            string[] parts = items[index].Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts is not [string workspace, string endpoint] || !Guid.TryParse(workspace, out Guid id) || id == Guid.Empty
                || !Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri))
            {
                throw Invalid(index);
            }

            string provider = uri.Host == "github.com" ? "GitHub" : "AzureDevOps";
            try
            {
                Uri normalized = HostedRepositoryReader.NormalizeEndpoint(provider, uri);
                scopes.Add($"{id:D}={normalized.AbsoluteUri.TrimEnd('/')}");
            }
            catch (WorkspaceProviderException)
            {
                // The endpoint rule speaks to a caller of a tool. The operator needs the variable and the entry.
                throw Invalid(index);
            }
        }

        return scopes;
    }

    private static InvalidOperationException Invalid(int index) => new(
        $"{Variable} entry {index + 1} is invalid. Use comma-separated workspace-id=https://github.com or " +
        "workspace-id=https://dev.azure.com/<organization> entries.");
}

/// <summary>
/// Holds the log entry for credential approvals that cannot be read.
/// </summary>
internal static partial class CredentialScopesLog
{
    /// <summary>
    /// Logs the recovery text. It names the variable and the entry, never the value.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Error, Message = "{Recovery}")]
    internal static partial void Invalid(ILogger logger, string recovery);
}
