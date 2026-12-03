using Epic.Designer.Domain;

namespace Epic.Domain.Tests;

[Property("Requirement", "designer-hosted-evidence")]
public sealed class DesignerImplementationUpdateTests
{
    private ImplementationUpdate Sut { get; } = Update(Assessment.Implemented, null, Location());

    private static readonly Guid s_source = Guid.NewGuid();

    private static ImplementationUpdate Update(Assessment assessment, string? gaps, params CodeLocation[] locations) =>
        new(new AssessmentRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "REQ-01",
            new(s_source, "refs/heads/main", new string('1', 40), DateTimeOffset.UnixEpoch), new("energy", "energy/pricing", "pricing"),
            "Record the price.", "Build the quote.", assessment, "Stores the quote.", gaps, DateTimeOffset.UnixEpoch, "reviewer", 1,
            "fingerprint"), [.. locations]);

    private static CodeLocation Location(int start = 1, int end = 2, string? entry = null) =>
        new(s_source, "src/Quote.cs", start, end, "quote = Build();", new string('2', 40), "Builds the quote.", entry);

    [Test]
    public async Task Validate_MatchesTheAssessmentWithItsEvidenceAndGaps()
    {
        // Arrange
        Sut.Validate();
        Update(Assessment.Partial, "The runtime check is missing.", Location()).Validate();
        Update(Assessment.NoImplementationFound, null).Validate();

        // Act
        Action act = () => Update(Assessment.Implemented, null).Validate();

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Update(Assessment.NoImplementationFound, null, Location()).Validate()).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Update(Assessment.Partial, " ", Location()).Validate()).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Update((Assessment)7, null, Location()).Validate()).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => (Update((Assessment)7, null) with { Locations = default }).Validate()).ThrowsExactly<DefinitionRuleException>();
    }

    [Test]
    public async Task Validate_RequiresDistinctValidRangesOfTheInspectedSource()
    {
        // Arrange
        Update(Assessment.Implemented, null, Location(1, 2), Location(1, 2, "canvas/App.yaml"), Location(3, 3)).Validate();

        // Act
        Action act = () => Update(Assessment.Implemented, null, Location(), Location()).Validate();

        // Assert
        await Assert.That(act).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Update(Assessment.Implemented, null, Location(0, 2)).Validate()).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Update(Assessment.Implemented, null, Location(3, 2)).Validate()).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() =>
            Update(Assessment.Implemented, null, Location() with { GitRepositorySourceId = Guid.NewGuid() }).Validate()).ThrowsExactly<DefinitionRuleException>();
        await Assert.That(() => Update(Assessment.Implemented, null, Location() with { Explanation = " " }).Validate()).ThrowsExactly<DefinitionRuleException>();
    }
}
