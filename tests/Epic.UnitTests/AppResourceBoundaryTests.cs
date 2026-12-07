using Epic.Mcp;

namespace Epic.UnitTests;

/// <summary>
/// Verifies which resources count as code that only an app view can use.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "mcp-app-only-resources")]
public sealed class AppResourceBoundaryTests
{
    /// <summary>
    /// Script is app code whatever its spelling or parameters; the app HTML and data are content for every client.
    /// </summary>
    /// <param name="mimeType">The media type a resource declares, or null when it declares none.</param>
    /// <param name="expected">Whether the resource is kept from a client without an app view.</param>
    [Test]
    [Arguments("text/javascript", true)]
    [Arguments("application/javascript", true)]
    [Arguments("Text/JavaScript", true)]
    [Arguments("text/javascript; charset=utf-8", true)]
    [Arguments(" text/javascript ;charset=utf-8", true)]
    [Arguments("text/html;profile=mcp-app", false)]
    [Arguments("text/html", false)]
    [Arguments("application/json", false)]
    [Arguments("text/javascript-template", false)]
    [Arguments("text/plain; note=text/javascript", false)]
    [Arguments("", false)]
    [Arguments(null, false)]
    public async Task IsAppCode_MediaType_IsTrueForScriptOnly(string? mimeType, bool expected)
    {
        // Arrange

        // Act
        bool actual = AppResourceBoundary.IsAppCode(mimeType);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }
}
