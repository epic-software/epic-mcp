using Epic.Mcp.Host;
using Epic.Mcp.Hosting;

namespace Epic.UnitTests;

[Property("Boundary", "Unit")]
public sealed class SelectionTests
{
    private static Func<string?, IReadOnlyList<string>> Sut => ModuleSelection.Parse;

    /// <summary>
    /// Keeps workspace setup available before any optional feature is selected.
    /// </summary>
    [Test, Property("Requirement", "selection")]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" \t ")]
    public async Task Parse_BlankValue_ReturnsWorkspace(string? value)
    {
        // Arrange

        // Act
        IReadOnlyList<string> result = Sut(value);

        // Assert
        await Assert.That(result).IsEquivalentTo(new[] { "workspace" }, CollectionOrdering.Matching);
    }

    [Test, Property("Requirement", "selection")]
    [Arguments("index, reviews", new[] { "index", "reviews", "workspace" })]
    [Arguments(" index ", new[] { "index", "workspace" })]
    [Arguments("reviews", new[] { "reviews", "workspace" })]
    [Arguments("index", new[] { "index", "workspace" })]
    [Arguments("workspace", new[] { "workspace" })]
    [Arguments("workspace,reviews", new[] { "reviews", "workspace" })]
    public async Task Parse_ValidIdentifiers_ReturnsTrimmedOrdinalOrder(string value, string[] expected)
    {
        // Arrange

        // Act
        IReadOnlyList<string> result = Sut(value);

        // Assert
        await Assert.That(result).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test, Property("Requirement", "selection")]
    [Arguments("reviews,reviews", "MOD002", "reviews")]
    [Arguments("workspace,workspace", "MOD002", "workspace")]
    [Arguments("reviews,,index", "MOD003", "Malformed")]
    [Arguments("reviews,", "MOD003", "Malformed")]
    [Arguments("Reviews", "MOD003", "Malformed")]
    [Arguments("../reviews", "MOD003", "Malformed")]
    public async Task Parse_InvalidValue_ThrowsClassifiedError(string value, string code, string context)
    {
        // Arrange

        // Act
        Func<IReadOnlyList<string>> act = () => Sut(value);

        // Assert
        ModuleException error = (await Assert.That(act).ThrowsExactly<ModuleException>())!;

        await Assert.That(error.Code).IsEqualTo(code);
        await Assert.That(error.Message).Contains(context, StringComparison.Ordinal);
        await Assert.That(error.InnerException).IsNull();
    }
}
