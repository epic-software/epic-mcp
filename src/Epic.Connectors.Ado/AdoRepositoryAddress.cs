namespace Epic.Connectors.Ado;

/// <summary>Resolves clone URLs without treating checkout labels as provider identifiers.</summary>
public sealed record AdoRepositoryAddress(Uri OrganizationUrl, string Project, string Repository)
{
    /// <summary>Accepts Azure DevOps HTTPS and SSH origins, including legacy hosts.</summary>
    public static AdoRepositoryAddress? Parse(string remote)
    {
        var ssh = false;
        if (remote.StartsWith("git@ssh.dev.azure.com:v3/", StringComparison.OrdinalIgnoreCase))
        {
            remote = "https://dev.azure.com/" + remote["git@ssh.dev.azure.com:v3/".Length..];
            ssh = true;
        }
        else if (remote.StartsWith("ssh://git@ssh.dev.azure.com/v3/", StringComparison.OrdinalIgnoreCase))
        {
            remote = "https://dev.azure.com/" + remote["ssh://git@ssh.dev.azure.com/v3/".Length..];
            ssh = true;
        }
        if (!Uri.TryCreate(remote, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if (uri.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase))
        {
            if (ssh && parts.Length == 3)
            {
                return Create("https://dev.azure.com/" + Uri.EscapeDataString(parts[0]), parts[1], parts[2]);
            }

            if (!ssh && parts.Length == 4 && parts[2] == "_git")
            {
                return Create("https://dev.azure.com/" + Uri.EscapeDataString(parts[0]), parts[1], parts[3]);
            }
        }
        if (uri.Host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase) && parts.Length == 3 && parts[1] == "_git")
        {
            return Create("https://" + uri.Host, parts[0], parts[2]);
        }

        return null;
    }

    /// <summary>Uses one identity for organization URLs that route to the same provider account.</summary>
    internal static string OrganizationKey(Uri url)
    {
        const string legacySuffix = ".visualstudio.com";
        var name = url.Host.EndsWith(legacySuffix, StringComparison.OrdinalIgnoreCase)
            ? url.Host[..^legacySuffix.Length]
            : url.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase)
                ? Uri.UnescapeDataString(url.AbsolutePath.Trim('/'))
                : null;
        return name is null ? url.AbsoluteUri.TrimEnd('/') : "https://dev.azure.com/" + Uri.EscapeDataString(name.ToLowerInvariant());
    }

    private static AdoRepositoryAddress? Create(string organization, string project, string repository) =>
        string.IsNullOrWhiteSpace(project) || string.IsNullOrWhiteSpace(repository) ? null : new(new Uri(organization), project, repository);
}
