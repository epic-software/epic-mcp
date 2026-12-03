using Epic.Designer.Domain;

namespace Epic.Domain.Tests;

[Property("Requirement", "designer-step-requirements")]
public sealed class DesignerRequirementTests
{
    private Requirement Sut { get; } = new Requirement(" req-01 ", "  Record the price. ");

    [Test]
    public async Task Requirement_NormalizesItsIdAndVersionsItsExactWording()
    {
        // Arrange

        // Act
        Requirement requirement = Sut;

        // Assert
        await Assert.That(requirement.Id).IsEqualTo("REQ-01");
        await Assert.That(requirement.Description).IsEqualTo("Record the price.");
        await Assert.That(() => new Requirement("REQ-02", " ")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => new Requirement(" ", "Text.")).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(Requirement.VersionOf(requirement.Description).Length).IsEqualTo(64);
        await Assert.That(Requirement.VersionOf(requirement.Description)).IsEqualTo(Requirement.VersionOf("Record the price."));
        await Assert.That(Requirement.VersionOf("Record the price")).IsNotEqualTo(Requirement.VersionOf("Record the price."));
    }
}
