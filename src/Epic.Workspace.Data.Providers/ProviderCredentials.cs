using Epic.Workspace.Contracts;
using Microsoft.Extensions.Logging;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Owns provider settings and limits credentials to the grant approved for each call.
/// </summary>
/// <remarks>
/// The approvals are read once, when the instance is created, and do not change afterwards. A token is read
/// from its host setting on every call and is never kept, so a refused token needs no further handling here.
/// An instance is safe to use from any thread.
/// </remarks>
public sealed class ProviderCredentials : IProviderCredentials
{
    private const string ScopesVariable = "EPIC_PROVIDER_CREDENTIAL_SCOPES";
    private const string GitHubVariable = "EPIC_GITHUB_TOKEN";
    private const string AdoVariable = "EPIC_ADO_PAT";

    private readonly HashSet<string> _approved;
    private readonly Func<string, string?> _read;

    /// <summary>
    /// Parses approvals at startup while leaving token reads until an operation needs them.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// An entry in <c>EPIC_PROVIDER_CREDENTIAL_SCOPES</c> is malformed or names an unsupported endpoint. The
    /// message names the variable and the position of the entry, never the value.
    /// </exception>
    public ProviderCredentials() : this(Environment.GetEnvironmentVariable(ScopesVariable), Environment.GetEnvironmentVariable)
    {
    }

    /// <summary>
    /// Reads tokens from the host's credential store while applying the same workspace approvals.
    /// </summary>
    /// <param name="configuredScopes">The operator's workspace and endpoint approvals, or null for public workspace reads.</param>
    /// <param name="read">A thread-safe lookup of the current credential by its Epic setting name.</param>
    public ProviderCredentials(string? configuredScopes, Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        _approved = Parse(configuredScopes);
        _read = read;
    }

    /// <inheritdoc />
    public ProviderCredential ForHost(string provider) => Read(provider, ProviderGrant.Host);

    /// <inheritdoc />
    public ProviderCredential ForConnection(WorkspaceProviderConnection connection)
    {
        string scope = $"{connection.WorkspaceId:D}={connection.ServiceUrl.AbsoluteUri.TrimEnd('/')}";
        return _approved.Contains(scope)
            ? Read(connection.Provider, ProviderGrant.Workspace)
            : new(connection.Provider, ProviderGrant.Workspace, null);
    }

    /// <inheritdoc />
    public bool IsConfigured(string provider) => ForHost(provider).Secret is not null;

    /// <summary>
    /// Answers a hosted read as <see cref="ForConnection"/> does, whatever its access and repositories: the
    /// operator approved an endpoint for a workspace, and the configured token is not narrowed.
    /// </summary>
    /// <inheritdoc />
    public ValueTask<ProviderCredential> ForConnectionAsync(ProviderCredentialRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValueTask.FromResult(ForConnection(request.Connection));
    }

    /// <summary>
    /// Answers a review call with the host grant, whatever its origin and access.
    /// </summary>
    /// <inheritdoc />
    public ValueTask<ProviderCredential> ForOriginAsync(ProviderOriginCredentialRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValueTask.FromResult(ForHost(request.Provider));
    }

    private ProviderCredential Read(string provider, ProviderGrant grant)
    {
        string? variable = provider switch
        {
            "GitHub" => GitHubVariable,
            "AzureDevOps" => AdoVariable,
            _ => null
        };
        return new(provider, grant, variable is null ? null : _read(variable), variable);
    }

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

    private static ProviderCredentialScopeException Invalid(int index) => new(
        $"{ScopesVariable} entry {index + 1} is invalid. Use comma-separated workspace-id=https://github.com or " +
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

/// <summary>
/// Identifies safe recovery text produced by the approval parser.
/// </summary>
internal sealed class ProviderCredentialScopeException(string recovery) : InvalidOperationException(recovery);
