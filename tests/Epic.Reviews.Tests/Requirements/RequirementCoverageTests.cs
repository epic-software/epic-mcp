using System.Reflection;
using System.Text.Json;
using Epic.Testing;
using Xunit;

namespace Epic.Reviews.Tests.Requirements;

public sealed class RequirementCoverageTests
{
    /// <summary>
    /// Requires every compiled acceptance method to name a canonical rule and every selected rule to have a method.
    /// </summary>
    /// <remarks>This inventory check proves traceability, not business correctness; executed assertions provide that evidence.</remarks>
    [Fact]
    [EpicRequirement("reviews-acceptance-traceability")]
    public async Task Metadata_CompiledAcceptanceMethods_CoversCanonicalCatalog()
    {
        string repository = RepositoryRoot();
        string document = "tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json";
        using JsonDocument catalog = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(repository, document), TestContext.Current.CancellationToken));
        string[] canonical = catalog.RootElement.GetProperty("requirements").EnumerateObject().Select(rule => rule.Name).ToArray();
        Assert.Equal(10, canonical.Length);
        MethodInfo[] methods = typeof(RequirementCoverageTests).Assembly.GetTypes()
            .Where(type => type.Namespace == "Epic.Reviews.Tests.Acceptance")
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttributes<FactAttribute>().Any())
            .OrderBy(method => method.DeclaringType!.FullName).ThenBy(method => method.Name).ToArray();
        Assert.NotEmpty(methods);
        var mappings = methods.Select(method => new
        {
            method = method.DeclaringType!.FullName + "." + method.Name,
            source = "tests/Epic.Reviews.Tests/Acceptance/" + method.DeclaringType.Name + ".cs",
            requirements = method.GetCustomAttributes<EpicRequirementAttribute>().Select(attribute =>
            {
                Assert.Contains(attribute.Id, canonical);
                Assert.Contains(new KeyValuePair<string, string>("Requirement", attribute.Id), attribute.GetTraits());
                return new { id = attribute.Id, source = document + "#/requirements/" + attribute.Id };
            }).OrderBy(x => x.id).ToArray()
        }).ToArray();
        Assert.All(mappings, mapping => Assert.NotEmpty(mapping.requirements));
        Assert.Equal(canonical.Order(), mappings.SelectMany(mapping => mapping.requirements).Select(x => x.id).Distinct().Order());

        if (Environment.GetEnvironmentVariable("EPIC_TEST_EVIDENCE_ROOT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            string json = JsonSerializer.Serialize(new { assembly = typeof(RequirementCoverageTests).Assembly.GetName().Name, mappings },
                new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\r\n") + "\r\n";
            await File.WriteAllTextAsync(Path.Combine(output, "reviews-compiled-requirements.json"), json, TestContext.Current.CancellationToken);
        }
    }

    internal static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Epic.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Cannot find the repository requirements.");
    }
}
