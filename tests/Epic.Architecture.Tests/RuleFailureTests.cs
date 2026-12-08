using System.Text.RegularExpressions;
using Epic.Testing;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps caller input that breaks a rule distinguishable from a programming error in every bounded context.
/// </summary>
/// <remarks>
/// A domain or application project signals a broken input rule with the exception its own context declares, and
/// the module of that context classifies it for the caller. An <see cref="ArgumentException"/> cannot carry that
/// meaning: the runtime and every library raise it for programming errors too, so a boundary that shows it to a
/// caller leaks internal messages, and a boundary that hides it turns invalid input into an unexplained server
/// error. <see cref="ArgumentNullException"/> and <see cref="ArgumentOutOfRangeException"/> stay available for
/// programming errors.
/// </remarks>
[Property("Boundary", "Architecture")]
public sealed partial class RuleFailureTests
{
    private static readonly string[] s_contexts = ["Designer", "Index", "Reviews", "Workspace"];

    private static string Sut => Path.Combine(RepositoryPaths.Root, "src");

    [GeneratedRegex("""new\s+ArgumentException\s*\(|\bArgumentException\s*\.\s*ThrowIf""", RegexOptions.CultureInvariant)]
    private static partial Regex PlainArgumentFailure();

    /// <summary>
    /// No domain or application project of a context raises a plain argument exception.
    /// </summary>
    [Test]
    public async Task ContextSources_SignalBrokenInputRules_WithTheExceptionOfTheirContext()
    {
        // Arrange
        string[] projects = [.. s_contexts.SelectMany(context => new[] { $"Epic.{context}.Domain", $"Epic.{context}" })];

        // Act
        string[] offenders = [.. projects
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(Sut, project), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
            .Where(file => PlainArgumentFailure().IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(Sut, file))];

        // Assert
        await Assert.That(offenders).IsEmpty().Because("Raise the rule exception of the context for caller input, " +
            "or ArgumentNullException, ArgumentOutOfRangeException or InvalidOperationException for a programming error: " + string.Join(", ", offenders));
    }

    /// <summary>
    /// Every context declares the rule exception in its domain, and it is not an argument exception.
    /// </summary>
    [Test]
    public async Task ContextDomains_DeclareARuleException_ThatIsNotAnArgumentException()
    {
        // Arrange
        Type[] rules =
        [
            typeof(Epic.Designer.Domain.DefinitionRuleException),
            typeof(Epic.Index.Domain.IndexRuleException),
            typeof(Epic.Reviews.Domain.ReviewRuleException),
            typeof(Epic.Workspace.Domain.WorkspaceRuleException)
        ];

        // Act
        Type[] offenders = [.. rules.Where(rule => rule.IsAssignableTo(typeof(ArgumentException)) || !rule.IsSealed)];

        // Assert
        await Assert.That(rules.Length).IsEqualTo(s_contexts.Length);
        await Assert.That(offenders).IsEmpty();
    }

    /// <summary>
    /// The scan finds the throw and the guard helper, and leaves programming-error exceptions and catch clauses alone.
    /// </summary>
    [Test]
    public async Task PlainArgumentFailure_RecognizesTheThrowAndTheGuardHelper()
    {
        await Assert.That(PlainArgumentFailure().IsMatch("""throw new ArgumentException("A name is required.", nameof(name));""")).IsTrue();
        await Assert.That(PlainArgumentFailure().IsMatch("ArgumentException.ThrowIfNullOrWhiteSpace(name);")).IsTrue();
        await Assert.That(PlainArgumentFailure().IsMatch("ArgumentNullException.ThrowIfNull(name);")).IsFalse();
        await Assert.That(PlainArgumentFailure().IsMatch("throw new ArgumentOutOfRangeException(nameof(count));")).IsFalse();
        await Assert.That(PlainArgumentFailure().IsMatch("catch (ArgumentException error)")).IsFalse();
    }
}
