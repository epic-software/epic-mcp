using Epic.Mcp.Host;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class SelectionTests
{
    /// <summary>
    /// Pins core-only selection without touching a filesystem or transport.
    /// </summary>
    [Theory, Trait("Requirement", "selection")]
    [InlineData(null)] [InlineData("")] [InlineData(" \t ")]
    public void Parse_BlankValue_ReturnsNoModules(string? value)
    {
        var result = ModuleSelection.Parse(value);

        Assert.Empty(result);
    }

    [Theory, Trait("Requirement", "selection")]
    [InlineData("prompt-assistance, reviews", new[] { "prompt-assistance", "reviews" })]
    [InlineData(" prompt-assistance ", new[] { "prompt-assistance" })]
    public void Parse_ValidIdentifiers_ReturnsTrimmedOrdinalOrder(string value, string[] expected)
    {
        var result = ModuleSelection.Parse(value);

        Assert.Equal(expected, result);
    }

    [Theory, Trait("Requirement", "selection")]
    [InlineData("reviews,reviews", "MOD002", "reviews")]
    [InlineData("reviews,,prompt-assistance", "MOD003", "Malformed")]
    [InlineData("reviews,", "MOD003", "Malformed")]
    [InlineData("Reviews", "MOD003", "Malformed")]
    [InlineData("../reviews", "MOD003", "Malformed")]
    public void Parse_InvalidValue_ThrowsClassifiedError(string value, string code, string context)
    {
        var error = Assert.Throws<ModuleException>(() => ModuleSelection.Parse(value));

        Assert.Equal(code, error.Code);
        Assert.Contains(context, error.Message, StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }
}
