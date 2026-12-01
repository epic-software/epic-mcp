using Epic.Designer.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "designer-hosted-evidence")]
public sealed class DesignerImplementationUpdateTests
{
    private static readonly Guid s_source = Guid.NewGuid();

    private static ImplementationUpdate Update(Assessment assessment, string? gaps, params CodeLocation[] locations) =>
        new(new AssessmentRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "REQ-01",
            new(s_source, "refs/heads/main", new string('1', 40), DateTimeOffset.UnixEpoch), new("energy", "energy/pricing", "pricing"),
            "Record the price.", "Build the quote.", assessment, "Stores the quote.", gaps, DateTimeOffset.UnixEpoch, "reviewer", 1,
            "fingerprint"), [.. locations]);

    private static CodeLocation Location(int start = 1, int end = 2, string? entry = null) =>
        new(s_source, "src/Quote.cs", start, end, "quote = Build();", new string('2', 40), "Builds the quote.", entry);

    [Fact]
    public void Validate_MatchesTheAssessmentWithItsEvidenceAndGaps()
    {
        Update(Assessment.Implemented, null, Location()).Validate();
        Update(Assessment.Partial, "The runtime check is missing.", Location()).Validate();
        Update(Assessment.NoImplementationFound, null).Validate();

        Assert.Throws<DefinitionRuleException>(() => Update(Assessment.Implemented, null).Validate());
        Assert.Throws<DefinitionRuleException>(() => Update(Assessment.NoImplementationFound, null, Location()).Validate());
        Assert.Throws<DefinitionRuleException>(() => Update(Assessment.Partial, " ", Location()).Validate());
        Assert.Throws<DefinitionRuleException>(() => Update((Assessment)7, null, Location()).Validate());
        Assert.Throws<DefinitionRuleException>(() => (Update((Assessment)7, null) with { Locations = default }).Validate());
    }

    [Fact]
    public void Validate_RequiresDistinctValidRangesOfTheInspectedSource()
    {
        Update(Assessment.Implemented, null, Location(1, 2), Location(1, 2, "canvas/App.yaml"), Location(3, 3)).Validate();

        Assert.Throws<DefinitionRuleException>(() => Update(Assessment.Implemented, null, Location(), Location()).Validate());
        Assert.Throws<DefinitionRuleException>(() => Update(Assessment.Implemented, null, Location(0, 2)).Validate());
        Assert.Throws<DefinitionRuleException>(() => Update(Assessment.Implemented, null, Location(3, 2)).Validate());
        Assert.Throws<DefinitionRuleException>(() =>
            Update(Assessment.Implemented, null, Location() with { GitRepositorySourceId = Guid.NewGuid() }).Validate());
        Assert.Throws<DefinitionRuleException>(() => Update(Assessment.Implemented, null, Location() with { Explanation = " " }).Validate());
    }
}
