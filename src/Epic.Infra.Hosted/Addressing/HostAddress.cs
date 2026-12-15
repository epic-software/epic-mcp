using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Epic.Infra.Hosted.Addressing;

/// <summary>
/// The address of the host that local Epic is connected to.
/// </summary>
/// <remarks>
/// It is an HTTPS origin: a scheme, a host name and a port, and nothing else. Every request to the host gets its
/// address from <see cref="Resolve(string)"/>, so no caller can direct a request, and with it the access token, to another
/// origin.
/// </remarks>
public sealed class HostAddress
{
    private HostAddress(Uri origin) => Origin = origin;

    /// <summary>
    /// Gets the origin, with <c>/</c> as its path.
    /// </summary>
    public Uri Origin { get; }

    /// <summary>
    /// Admits a configured value as the address of a host.
    /// </summary>
    /// <param name="value">The configured value.</param>
    /// <param name="address">The address, when the value is admitted.</param>
    /// <param name="problem">What is wrong with the value, when it is refused. It does not repeat the value.</param>
    /// <returns><see langword="true"/> when the value is an HTTPS origin.</returns>
    public static bool TryCreate(string? value, [NotNullWhen(true)] out HostAddress? address, [NotNullWhen(false)] out string? problem)
    {
        address = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? candidate) || candidate.Host.Length == 0)
        {
            problem = "it is not an absolute address";
            return false;
        }

        if (candidate.Scheme != Uri.UriSchemeHttps)
        {
            problem = "it does not use HTTPS";
            return false;
        }

        if (candidate.UserInfo.Length != 0 || candidate.AbsolutePath != "/" || candidate.Query.Length != 0 || candidate.Fragment.Length != 0)
        {
            problem = "it has more than a host name and a port";
            return false;
        }

        address = new(new(candidate.GetLeftPart(UriPartial.Authority) + "/"));
        problem = null;
        return true;
    }

    /// <summary>
    /// Tells whether an address belongs to this host.
    /// </summary>
    /// <param name="candidate">An absolute address.</param>
    /// <returns><see langword="true"/> when scheme, host name and port are those of this host.</returns>
    public bool Owns(Uri candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.IsAbsoluteUri && candidate.Scheme == Origin.Scheme && candidate.Port == Origin.Port
            && string.Equals(candidate.IdnHost, Origin.IdnHost, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gives the address of a path on this host.
    /// </summary>
    /// <param name="path">An absolute path whose segments are already escaped, such as <c>/api/index/catalog</c>.</param>
    /// <returns>The address of the path.</returns>
    /// <exception cref="ArgumentException">
    /// The path is not absolute, carries a query or a fragment, or changes when it is normalised, as a path with a
    /// <c>..</c> segment does.
    /// </exception>
    public Uri Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (path[0] != '/' || path.StartsWith("//", StringComparison.Ordinal)
            || !Uri.TryCreate(Origin, path, out Uri? target) || !Owns(target) || target.AbsolutePath != path
            || target.Query.Length != 0 || target.Fragment.Length != 0)
        {
            throw new ArgumentException("The path does not name one resource of the host.", nameof(path));
        }

        return target;
    }

    /// <summary>
    /// Gives the address of a path on this host with query values.
    /// </summary>
    /// <param name="path">An absolute path whose segments are already escaped, such as <c>/api/index/catalog</c>.</param>
    /// <param name="query">The names and values of the query, as they are. Each is escaped here, so a value cannot add a parameter.</param>
    /// <returns>The address of the path, with the query when there is a value.</returns>
    /// <exception cref="ArgumentException">The path is one that <see cref="Resolve(string)"/> refuses.</exception>
    public Uri Resolve(string path, IReadOnlyList<KeyValuePair<string, string>> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        Uri target = Resolve(path);
        return query.Count == 0
            ? target
            : new(target.AbsoluteUri + "?" + string.Join('&',
                query.Select(static pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}")));
    }

    /// <summary>
    /// Gets the origin as a browser writes it, for a page that sends requests to this host itself.
    /// </summary>
    /// <value>
    /// <c>https://</c>, the host name as .NET renders it in ASCII (<see cref="Uri.IdnHost"/>, punycode for an
    /// internationalized name) in lower case, and <c>:</c> with the port only when it is not 443, without a trailing
    /// slash. For ordinary names that is the text that <c>new URL(…).origin</c> gives in a browser. For a name whose
    /// rendering by .NET differs from a browser's, the page finds that the origin it is given is not its own, refuses
    /// it and reads through the tools. <see langword="null"/> for a host given as an IP address: the connection policy
    /// of a page does not match an IP address as a source, so no page is pointed at it. Also
    /// <see langword="null"/> when the text would not be read back as itself, so every origin given here is the one
    /// that <see cref="IsBrowserOrigin(string)"/> admits.
    /// </value>
    public string? BrowserOrigin => Render(Origin) is { } origin && TryCreate(origin, out HostAddress? again, out _) && Render(again.Origin) == origin
        ? origin
        : null;

    /// <summary>
    /// Tells whether a text is the origin of a host as <see cref="BrowserOrigin"/> writes it, and nothing else.
    /// </summary>
    /// <param name="value">The text.</param>
    /// <returns><see langword="true"/> when the text is an address of a host whose <see cref="BrowserOrigin"/> is that text.</returns>
    public static bool IsBrowserOrigin(string? value) =>
        TryCreate(value, out HostAddress? address, out _) && string.Equals(address.BrowserOrigin, value, StringComparison.Ordinal);

    private static string? Render(Uri origin) => origin.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6
        ? null
        : $"https://{origin.IdnHost.ToLowerInvariant()}{(origin.IsDefaultPort ? "" : ":" + origin.Port.ToString(CultureInfo.InvariantCulture))}";

    /// <summary>
    /// Returns the origin without a trailing slash.
    /// </summary>
    /// <returns>The origin, such as <c>https://epic.example</c>.</returns>
    public override string ToString() => Origin.GetLeftPart(UriPartial.Authority);
}
