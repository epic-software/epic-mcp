using System.Globalization;
using System.Text.Json;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Resolves lightweight Azure Boards metadata inside the selected Azure DevOps organization.
/// </summary>
internal sealed class AdoWorkItemProvider(HostedProviderHttp http) : IWorkspaceWorkItemProvider
{
    /// <inheritdoc />
    public string Provider => "AzureDevOps";

    /// <inheritdoc />
    public async Task<WorkspaceWorkItem> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken)
    {
        Uri endpoint = HostedRepositoryReader.NormalizeEndpoint(Provider, connection.ServiceUrl);
        string id = ParseId(endpoint, locator).ToString(CultureInfo.InvariantCulture);
        var route = new Uri(endpoint, $"_apis/wit/workitems/{id}?api-version=7.1&fields=System.Id,System.Title,System.TeamProject");
        var request = new ProviderCredentialRequest(connection with { ServiceUrl = endpoint }, ProviderAccessKind.WorkItems, []);
        JsonElement payload = await http.JsonAsync(request,
            new HostedProviderRoute(route, "/{organization}/_apis/wit/workitems/{id}"), cancellationToken).ConfigureAwait(false);

        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("id", out JsonElement nativeId)
            || nativeId.ValueKind != JsonValueKind.Number || !nativeId.TryGetInt32(out int returnedId)
            || returnedId.ToString(CultureInfo.InvariantCulture) != id
            || !payload.TryGetProperty("fields", out JsonElement fields) || fields.ValueKind != JsonValueKind.Object)
        {
            throw WorkspaceProviderException.Unavailable("Azure DevOps returned an invalid work-item identity.");
        }

        string? title = Field(fields, "System.Title");
        string? project = Field(fields, "System.TeamProject");
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(project)
            || project is "." or ".." || project.Any(character => char.IsControl(character) || character is '/' or '\\'))
        {
            throw WorkspaceProviderException.Unavailable("Azure DevOps returned incomplete work-item metadata.");
        }

        var url = new Uri(endpoint, $"{Uri.EscapeDataString(project)}/_workitems/edit/{id}");
        return new(id, id, title, url, endpoint.AbsolutePath.Trim('/'));
    }

    private static int ParseId(Uri endpoint, string locator)
    {
        if (TryId(locator, out int id))
        {
            return id;
        }

        if (Uri.TryCreate(locator, UriKind.Absolute, out Uri? url)
            && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0)
        {
            string[] path = url.AbsolutePath.Trim('/').Split('/');
            var authority = new UriBuilder(url.Scheme, url.Host);
            bool modern = url.Host == "dev.azure.com";
            if (modern)
            {
                authority.Path = path[0];
            }

            string[] itemPath = modern ? path[1..] : path;
            if (itemPath is [_, "_workitems", "edit", _] or ["_workitems", "edit", _]
                && TryId(itemPath[^1], out id)
                && HostedRepositoryReader.NormalizeEndpoint("AzureDevOps", authority.Uri) == endpoint)
            {
                return id;
            }
        }

        throw WorkspaceProviderException.Invalid("Use a positive work-item number or an Azure Boards URL in the selected organization.");
    }

    private static bool TryId(string value, out int id) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    private static string? Field(JsonElement fields, string name) =>
        fields.TryGetProperty(name, out JsonElement field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
