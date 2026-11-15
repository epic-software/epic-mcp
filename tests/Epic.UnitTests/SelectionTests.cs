using Epic.Mcp.Host;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class SelectionTests
{
    /// <summary>
    /// Keeps workspace setup available before any optional feature is selected.
    /// </summary>
    [Theory, Trait("Requirement", "selection")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void Parse_BlankValue_ReturnsWorkspace(string? value)
    {
        IReadOnlyList<string> result = ModuleSelection.Parse(value);

        Assert.Equal(new[] { "workspace" }, result);
    }

    [Theory, Trait("Requirement", "selection")]
    [InlineData("index, reviews", new[] { "index", "reviews", "workspace" })]
    [InlineData(" index ", new[] { "index", "workspace" })]
    [InlineData("reviews", new[] { "reviews", "workspace" })]
    [InlineData("index", new[] { "index", "workspace" })]
    [InlineData("workspace", new[] { "workspace" })]
    [InlineData("workspace,reviews", new[] { "reviews", "workspace" })]
    public void Parse_ValidIdentifiers_ReturnsTrimmedOrdinalOrder(string value, string[] expected)
    {
        IReadOnlyList<string> result = ModuleSelection.Parse(value);

        Assert.Equal(expected, result);
    }

    [Theory, Trait("Requirement", "selection")]
    [InlineData("reviews,reviews", "MOD002", "reviews")]
    [InlineData("workspace,workspace", "MOD002", "workspace")]
    [InlineData("reviews,,index", "MOD003", "Malformed")]
    [InlineData("reviews,", "MOD003", "Malformed")]
    [InlineData("Reviews", "MOD003", "Malformed")]
    [InlineData("../reviews", "MOD003", "Malformed")]
    public void Parse_InvalidValue_ThrowsClassifiedError(string value, string code, string context)
    {
        ModuleException error = Assert.Throws<ModuleException>(() => ModuleSelection.Parse(value));

        Assert.Equal(code, error.Code);
        Assert.Contains(context, error.Message, StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }
}
