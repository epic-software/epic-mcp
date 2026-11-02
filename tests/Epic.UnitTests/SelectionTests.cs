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
    [InlineData("findings, analysis", new[] { "analysis", "findings" })]
    [InlineData(" prompt-assistance ", new[] { "prompt-assistance" })]
    public void Parse_ValidIdentifiers_ReturnsTrimmedOrdinalOrder(string value, string[] expected)
    {
        var result = ModuleSelection.Parse(value);

        Assert.Equal(expected, result);
    }

    [Theory, Trait("Requirement", "selection")]
    [InlineData("analysis,analysis", "MOD002", "analysis")]
    [InlineData("analysis,,findings", "MOD003", "Malformed")]
    [InlineData("analysis,", "MOD003", "Malformed")]
    [InlineData("Analysis", "MOD003", "Malformed")]
    [InlineData("../analysis", "MOD003", "Malformed")]
    public void Parse_InvalidValue_ThrowsClassifiedError(string value, string code, string context)
    {
        var error = Assert.Throws<ModuleException>(() => ModuleSelection.Parse(value));

        Assert.Equal(code, error.Code);
        Assert.Contains(context, error.Message, StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }
}
