using System.Net;

namespace Epic.Mcp.Host;

/// <summary>
/// Tells a request addressed to the loopback shell from one a browser was tricked into sending there.
/// </summary>
/// <remarks>
/// A page on another site can point its own host name at the loopback address (DNS rebinding) and so reach a
/// local listener from a browser. Such a request still names the foreign host in its Host header and, where
/// the browser sends one, in its Origin header. The shell is only ever addressed by the loopback IP address
/// and port it listens on, so every other name is refused before the token is looked at.
/// </remarks>
internal static class UiRequestOrigin
{
    /// <summary>
    /// Decides whether a request names the shell's own address.
    /// </summary>
    /// <param name="host">The Host header of the request.</param>
    /// <param name="origin">The Origin header of the request, or null or empty when the client sent none.</param>
    /// <param name="address">The loopback address the shell listens on.</param>
    /// <param name="port">The port the request arrived on.</param>
    /// <returns>
    /// True when the Host header is the listening address and port, and the Origin header, if any, is the HTTP
    /// origin of that same address and port.
    /// </returns>
    internal static bool IsLocal(HostString host, string? origin, IPAddress address, int port)
    {
        if (!host.HasValue || !Names(host.Host, host.Port ?? 80, address, port))
        {
            return false;
        }

        // A client that is not a browser sends no Origin. A browser that sends one must name this shell.
        return string.IsNullOrEmpty(origin)
            || (Uri.TryCreate(origin, UriKind.Absolute, out Uri? source) && source.Scheme == Uri.UriSchemeHttp
                && source.AbsolutePath == "/" && source.Query.Length == 0 && source.UserInfo.Length == 0
                && Names(source.Host, source.Port, address, port));
    }

    private static bool Names(string host, int hostPort, IPAddress address, int port) =>
        hostPort == port && IPAddress.TryParse(host.AsSpan().Trim("[]"), out IPAddress? named) && named.Equals(address);
}
