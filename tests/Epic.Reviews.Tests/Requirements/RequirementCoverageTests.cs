using System.Reflection;
using System.Text.Json;
using Epic.Testing;

namespace Epic.Reviews.Tests.Requirements;

/// <summary>
/// Compares compiled acceptance attributes with the canonical requirements catalog on disk.
/// </summary>
public sealed class RequirementCoverageTests
{
    private static string Sut => RepositoryRoot();

    /// <summary>
    /// Requires every compiled acceptance method to name a canonical rule and every selected rule to have a method.
    /// </summary>
    /// <remarks>This inventory check proves traceability, not business correctness; executed assertions provide that evidence.</remarks>
    [Test]
    [EpicRequirement("reviews-acceptance-traceability")]
    public async Task Metadata_CompiledAcceptanceMethods_CoversCanonicalCatalog(CancellationToken cancellationToken)
    {
        // Arrange
        string repository = Sut;
        string document = "tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json";
        using var catalog = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(repository, document), cancellationToken));

        // Act
        string[] canonical = catalog.RootElement.GetProperty("requirements").EnumerateObject().Select(rule => rule.Name).ToArray();

        // Assert
        await Assert.That(canonical.Length).IsEqualTo(12);
        MethodInfo[] methods = typeof(RequirementCoverageTests).Assembly.GetTypes()
            .Where(type => type.Namespace == "Epic.Reviews.Tests.Acceptance")
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttributes<TestAttribute>().Any())
            .OrderBy(method => method.DeclaringType!.FullName).ThenBy(method => method.Name).ToArray();
        await Assert.That(methods).IsNotEmpty();
        var mappings = methods.Select(method => new
        {
            method = method.DeclaringType!.FullName + "." + method.Name,
            source = "tests/Epic.Reviews.Tests/Acceptance/" + method.DeclaringType.Name + ".cs",
            requirements = method.GetCustomAttributes<EpicRequirementAttribute>().Select(attribute => new { id = attribute.Id, source = document + "#/requirements/" + attribute.Id }).OrderBy(x => x.id).ToArray()
        }).ToArray();
        foreach (var mapping in mappings)
        {
            await Assert.That(mapping.requirements).IsNotEmpty();
        }
        await Assert.That(mappings.SelectMany(mapping => mapping.requirements).Select(x => x.id).Distinct().Order()).IsEquivalentTo(canonical.Order(), CollectionOrdering.Matching);

        if (Environment.GetEnvironmentVariable("EPIC_TEST_EVIDENCE_ROOT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            string json = JsonSerializer.Serialize(new { assembly = typeof(RequirementCoverageTests).Assembly.GetName().Name, mappings },
                new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\r\n") + "\r\n";
            await File.WriteAllTextAsync(Path.Combine(output, "reviews-compiled-requirements.json"), json, cancellationToken);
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
