using System.Text.Json;
using Epic.Domain;
using Epic.Labs.Findings.Domain;
using Epic.Labs.Index.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "domain-dependencies")]
public sealed class BoundaryTests
{
    [Theory]
    [InlineData(typeof(Settings))]
    [InlineData(typeof(Finding))]
    [InlineData(typeof(KnowledgeIndex))]
    public void DomainAssembly_HasOnlyFrameworkDependencies(Type model)
    {
        var dependencies = model.Assembly.GetReferencedAssemblies();

        Assert.All(dependencies, dependency => Assert.StartsWith("System.", dependency.Name!, StringComparison.Ordinal));
    }

    [Fact]
    public void RetainedClassifiedConcepts_HaveAnImplementationWithoutPromotingUnclassifiedVocabulary()
    {
        using var snapshot = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "finding-model.json")));
        var concepts = snapshot.RootElement.GetProperty("concepts").EnumerateArray().ToArray();
        var findingsDomain = typeof(Finding).Assembly;
        Assert.Equal("Epic.Labs.Findings.Domain", findingsDomain.GetName().Name);
        var types = findingsDomain.GetExportedTypes();
        Assert.All(types, type => Assert.True(type.Namespace == "Epic.Labs.Findings.Domain" ||
            type.Namespace?.StartsWith("Epic.Labs.Findings.Domain.", StringComparison.Ordinal) == true));
        var reviewTypes = types.ToLookup(type => type.Name, StringComparer.Ordinal);
        var sharedTypes = typeof(Settings).Assembly.GetExportedTypes().ToLookup(type => type.Name, StringComparer.Ordinal);

        Assert.Equal(20, concepts.Length);
        foreach (var concept in concepts)
        {
            var name = concept.GetProperty("name").GetString();
            Assert.Single(reviewTypes[name!]);
            Assert.Empty(sharedTypes[name!]);
        }
        Assert.Empty(reviewTypes["Repository"]);
        Assert.Empty(reviewTypes["Scan"]);
        Assert.Empty(reviewTypes["FindingResolutionDecision"]);
    }
}
