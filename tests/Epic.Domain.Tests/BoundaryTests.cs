using System.Text.Json;
using Epic.Domain.Reviews;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "domain-dependencies")]
public sealed class BoundaryTests
{
    [Fact]
    public void DomainAssembly_HasOnlyFrameworkDependencies()
    {
        var dependencies = typeof(Finding).Assembly.GetReferencedAssemblies();

        Assert.All(dependencies, dependency => Assert.StartsWith("System.", dependency.Name!, StringComparison.Ordinal));
    }

    [Fact]
    public void RetainedClassifiedConcepts_HaveAnImplementationWithoutPromotingUnclassifiedVocabulary()
    {
        using var snapshot = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "finding-model.json")));
        var concepts = snapshot.RootElement.GetProperty("concepts").EnumerateArray().ToArray();
        var reviewTypes = typeof(Finding).Assembly.GetExportedTypes()
            .Where(type => type.Namespace == "Epic.Domain.Reviews" ||
                type.Namespace?.StartsWith("Epic.Domain.Reviews.", StringComparison.Ordinal) == true)
            .ToLookup(type => type.Name, StringComparer.Ordinal);

        Assert.Equal(20, concepts.Length);
        foreach (var concept in concepts)
        {
            var name = concept.GetProperty("name").GetString();
            Assert.Single(reviewTypes[name!]);
        }
        Assert.Empty(reviewTypes["Repository"]);
        Assert.Empty(reviewTypes["Scan"]);
        Assert.Empty(reviewTypes["FindingResolutionDecision"]);
    }
}
