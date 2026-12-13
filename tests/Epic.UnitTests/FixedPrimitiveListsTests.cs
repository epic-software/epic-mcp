using System.Text.Json.Nodes;
using Epic.Mcp.Hosting;

namespace Epic.UnitTests;

/// <summary>
/// Checks which outgoing results get the lifetime of the fixed lists.
/// </summary>
[Property("Boundary", "Unit")]
public sealed class FixedPrimitiveListsTests
{
    /// <summary>
    /// The result of discovery gets the lifetime of the lists in place of the zero that the SDK sends.
    /// </summary>
    [Test, Property("Requirement", "mcp-fixed-lists")]
    public async Task KeepDiscovery_DiscoverResult_GetsTheLifetimeOfTheLists()
    {
        // Arrange
        JsonObject result = JsonNode.Parse("""{"supportedVersions":["2026-07-28"],"capabilities":{},"ttlMs":0,"cacheScope":"private"}""")!.AsObject();

        // Act
        FixedPrimitiveLists.KeepDiscovery(result);

        // Assert
        await Assert.That(result.ToJsonString())
            .IsEqualTo("""{"supportedVersions":["2026-07-28"],"capabilities":{},"ttlMs":300000,"cacheScope":"private"}""");
    }

    /// <summary>
    /// A handshake result, a list, a resource and a discovery result without a lifetime are left as they are.
    /// </summary>
    /// <param name="json">The result object of one outgoing response.</param>
    [Test, Property("Requirement", "mcp-fixed-lists")]
    [Arguments("""{"protocolVersion":"2025-11-25","capabilities":{},"serverInfo":{"name":"epic"}}""")]
    [Arguments("""{"tools":[],"ttlMs":0,"cacheScope":"private"}""")]
    [Arguments("""{"contents":[],"ttlMs":0}""")]
    [Arguments("""{"supportedVersions":["2026-07-28"],"capabilities":{}}""")]
    public async Task KeepDiscovery_OtherResult_IsLeftAlone(string json)
    {
        // Arrange
        JsonObject result = JsonNode.Parse(json)!.AsObject();

        // Act
        FixedPrimitiveLists.KeepDiscovery(result);

        // Assert
        await Assert.That(result.ToJsonString()).IsEqualTo(json);
    }
}
