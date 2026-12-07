using System.Net;
using Epic.Mcp.Host;
using Microsoft.AspNetCore.Http;

namespace Epic.UnitTests;

/// <summary>
/// Verifies which requests the loopback shell accepts as addressed to itself.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "http-shell-origin")]
public sealed class UiRequestOriginTests
{
    /// <summary>
    /// Only the listening loopback address and port pass, in the Host header and in the Origin header when one is sent.
    /// </summary>
    /// <param name="host">The Host header of the request.</param>
    /// <param name="origin">The Origin header of the request, or null when the client sent none.</param>
    /// <param name="expected">Whether the shell serves the request.</param>
    [Test]
    [Arguments("127.0.0.1:5123", null, true)]
    [Arguments("127.0.0.1:5123", "", true)]
    [Arguments("127.0.0.1:5123", "http://127.0.0.1:5123", true)]
    [Arguments("attacker.example:5123", null, false)]
    [Arguments("localhost:5123", null, false)]
    [Arguments("127.0.0.1:5124", null, false)]
    [Arguments("127.0.0.1", null, false)]
    [Arguments("127.0.0.2:5123", null, false)]
    [Arguments("[::1]:5123", null, false)]
    [Arguments("", null, false)]
    [Arguments("127.0.0.1:5123", "http://attacker.example:5123", false)]
    [Arguments("127.0.0.1:5123", "http://127.0.0.1:5124", false)]
    [Arguments("127.0.0.1:5123", "https://127.0.0.1:5123", false)]
    [Arguments("127.0.0.1:5123", "http://localhost:5123", false)]
    [Arguments("127.0.0.1:5123", "null", false)]
    [Arguments("127.0.0.1:5123", "http://127.0.0.1:5123,http://attacker.example", false)]
    public async Task IsLocal_HostAndOrigin_AcceptsOnlyTheListeningAddress(string host, string? origin, bool expected)
    {
        // Arrange
        IPAddress address = IPAddress.Loopback;

        // Act
        bool actual = UiRequestOrigin.IsLocal(new HostString(host), origin, address, 5123);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// A shell that listens on the IPv6 loopback address or on the default HTTP port is addressed the way a browser writes it.
    /// </summary>
    /// <param name="address">The loopback address the shell listens on.</param>
    /// <param name="port">The port the request arrived on.</param>
    /// <param name="host">The Host header of the request.</param>
    /// <param name="origin">The Origin header of the request.</param>
    [Test]
    [Arguments("::1", 5123, "[::1]:5123", "http://[::1]:5123")]
    [Arguments("127.0.0.1", 80, "127.0.0.1", "http://127.0.0.1")]
    public async Task IsLocal_BracketedAddressOrDefaultPort_IsAccepted(string address, int port, string host, string origin)
    {
        // Arrange
        var listening = IPAddress.Parse(address);

        // Act
        bool actual = UiRequestOrigin.IsLocal(new HostString(host), origin, listening, port);

        // Assert
        await Assert.That(actual).IsTrue();
    }
}
