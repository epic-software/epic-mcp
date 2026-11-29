using Epic.Designer.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "designer-step-requirements")]
public sealed class DesignerRequirementTests
{
    [Fact]
    public void Requirement_NormalizesItsIdAndVersionsItsExactWording()
    {
        var requirement = new Requirement(" req-01 ", "  Record the price. ");

        Assert.Equal("REQ-01", requirement.Id);
        Assert.Equal("Record the price.", requirement.Description);
        Assert.Throws<DefinitionRuleException>(() => new Requirement("REQ-02", " "));
        Assert.Throws<DefinitionRuleException>(() => new Requirement(" ", "Text."));
        Assert.Equal(64, Requirement.VersionOf(requirement.Description).Length);
        Assert.Equal(Requirement.VersionOf("Record the price."), Requirement.VersionOf(requirement.Description));
        Assert.NotEqual(Requirement.VersionOf("Record the price."), Requirement.VersionOf("Record the price"));
    }
}
