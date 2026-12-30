using System.Diagnostics.CodeAnalysis;

namespace Epic.Workspace.Contracts;

/// <summary>
/// Holds what a Git origin on Azure DevOps Services names: an organization, a project and a repository.
/// </summary>
/// <remarks>
/// The reader of a typed address, the hosted reader of the origin of a checkout and the Azure DevOps connector read
/// an origin here. The parts are decoded and not blank, and nothing more is known of them: a name can still hold a
/// slash or a control character. Each caller decides which organization it admits. The two readers also check the
/// project with <see cref="IsValidProject"/> and the repository with <see cref="IsValidSegment"/>. The connector
/// checks neither.
/// </remarks>
/// <param name="OrganizationUrl">
/// The address of the organization, in the host form of the origin: <c>https://dev.azure.com/{organization}</c> or
/// <c>https://{organization}.visualstudio.com/</c>.
/// </param>
/// <param name="Project">The name of the project, decoded.</param>
/// <param name="Repository">The name of the repository, decoded.</param>
internal sealed record AzureDevOpsOrigin(Uri OrganizationUrl, string Project, string Repository)
{
    internal const string CloudHost = "dev.azure.com";
    internal const string LegacyHostSuffix = ".visualstudio.com";

    private const string CloudAddress = "https://" + CloudHost + "/";
    private const string ScpPrefix = "git@ssh." + CloudHost + ":v3/";
    private const string SshPrefix = "ssh://git@ssh." + CloudHost + "/v3/";
    private const string GitSegment = "_git";

    /// <summary>
    /// Reads an HTTPS or SSH clone URL without accepting lookalike hosts.
    /// </summary>
    /// <param name="text">The Git origin. May be <see langword="null"/> or empty.</param>
    /// <param name="origin">What the origin names, or <see langword="null"/> when it is not accepted.</param>
    /// <returns>
    /// <see langword="true"/> for <c>https://dev.azure.com/{organization}/{project}/_git/{repository}</c>,
    /// <c>https://{organization}.visualstudio.com/{project}/_git/{repository}</c> and the two SSH forms of
    /// <c>ssh.dev.azure.com</c>; otherwise <see langword="false"/>.
    /// </returns>
    internal static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out AzureDevOpsOrigin? origin)
    {
        origin = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        // An SSH origin names the same path as HTTPS, without the "_git" segment.
        string? sshPath = text.StartsWith(ScpPrefix, StringComparison.OrdinalIgnoreCase) ? text[ScpPrefix.Length..]
            : text.StartsWith(SshPrefix, StringComparison.OrdinalIgnoreCase) ? text[SshPrefix.Length..]
            : null;
        string candidate = sshPath is null ? text : CloudAddress + sshPath;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        string[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if (uri.Host.Equals(CloudHost, StringComparison.OrdinalIgnoreCase))
        {
            if (sshPath is not null)
            {
                return parts.Length == 3 && TryCreate(CreateCloudAddress(parts[0]), parts[1], parts[2], out origin);
            }

            return parts.Length == 4 && parts[2] == GitSegment
                && TryCreate(CreateCloudAddress(parts[0]), parts[1], parts[3], out origin);
        }

        return IsLegacyHost(uri.Host)
            && parts.Length == 3 && parts[1] == GitSegment
            && TryCreate("https://" + uri.Host, parts[0], parts[2], out origin);
    }

    /// <summary>
    /// Admits a decoded project or repository name as one route segment.
    /// </summary>
    internal static bool IsValidSegment(string value) => !string.IsNullOrWhiteSpace(value) && value is not ("." or "..")
        && !value.Any(character => char.IsControl(character) || character is '/' or '\\');

    /// <summary>
    /// Admits a decoded project name as one route segment that can name a project.
    /// </summary>
    /// <remarks>
    /// A project name must not start with an underscore (Microsoft Learn, "Naming restrictions and conventions").
    /// Such a segment names a route of the service itself, such as <c>_apis</c>. The rule is not applied to a
    /// repository: that segment follows <c>_git/</c> or <c>repositories/</c> and cannot be taken for a route of the
    /// service. <see cref="TryParse"/> does not apply the rule at all.
    /// </remarks>
    internal static bool IsValidProject(string segment) => IsValidSegment(segment) && !segment.StartsWith('_', StringComparison.Ordinal);

    /// <summary>
    /// Builds the address of an organization on <c>dev.azure.com</c> from its name.
    /// </summary>
    internal static string CreateCloudAddress(string name) => CloudAddress + Uri.EscapeDataString(name);

    /// <summary>
    /// Tells whether a host is one organization below <c>visualstudio.com</c>, and not the domain itself or a
    /// host nested deeper.
    /// </summary>
    internal static bool IsLegacyHost(string host) =>
        host.Length > LegacyHostSuffix.Length
        && host.EndsWith(LegacyHostSuffix, StringComparison.OrdinalIgnoreCase)
        && !host.AsSpan(0, host.Length - LegacyHostSuffix.Length).Contains('.');

    private static bool TryCreate(string organizationAddress, string project, string repository, [NotNullWhen(true)] out AzureDevOpsOrigin? origin)
    {
        origin = !string.IsNullOrWhiteSpace(project)
            && !string.IsNullOrWhiteSpace(repository)
            && Uri.TryCreate(organizationAddress, UriKind.Absolute, out Uri? organization)
                ? new AzureDevOpsOrigin(organization, project, repository)
                : null;
        return origin is not null;
    }
}
