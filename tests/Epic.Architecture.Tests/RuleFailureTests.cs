using Epic.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
public sealed class RuleFailureTests
{
    private static readonly string[] s_contexts = ["Designer", "Index", "Reviews", "Workspace"];

    private static string Sut => Path.Combine(RepositoryPaths.Root, "src");

    /// <summary>
    /// No domain or application project of a context raises a plain argument exception.
    /// </summary>
    [Test]
    public async Task ContextSources_SignalBrokenInputRules_WithTheExceptionOfTheirContext()
    {
        // Arrange
        string[] projects = [.. s_contexts.SelectMany(context => new[] { $"Epic.{context}.Domain", $"Epic.{context}" })];

        // Act
        string[] offenders = [.. projects.SelectMany(project => PlainArgumentFailures(
            Directory.EnumerateFiles(Path.Combine(Sut, project), "*.cs", SearchOption.AllDirectories)
                .Where(file => !file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
                .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: Path.GetRelativePath(Sut, file)))))];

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
    [Arguments("class C { void M() => throw new ArgumentException(); }", 1)]
    [Arguments("class C { void M() => throw new global::System.ArgumentException(); }", 1)]
    [Arguments("using Rule = System.ArgumentException; class C { Rule M() => new(); }", 1)]
    [Arguments("using static System.ArgumentException; class C { void M(string name) => ThrowIfNullOrWhiteSpace(name); }", 1)]
    [Arguments("class C { void M(ExternalDto dto) => ArgumentException.ThrowIfNullOrWhiteSpace(dto.Name); }", 1)]
    [Arguments("class C { void M(string name) => ArgumentNullException.ThrowIfNull(name); }", 0)]
    [Arguments("class C { void M() => throw new ArgumentOutOfRangeException(); }", 0)]
    [Arguments("class C { void M() { try { } catch (ArgumentException) { } } } // throw new ArgumentException();", 0)]
    public async Task PlainArgumentFailure_ResolvesTheExceptionTypeAndIgnoresTrivia(string source, int expected) =>
        await Assert.That(PlainArgumentFailures([CSharpSyntaxTree.ParseText(source)]).Count()).IsEqualTo(expected);

    private static IEnumerable<string> PlainArgumentFailures(IEnumerable<SyntaxTree> trees)
    {
        var compilation = CSharpCompilation.Create("ArgumentRuleGuard",
            trees.Append(CSharpSyntaxTree.ParseText("global using System;")),
            [MetadataReference.CreateFromFile(typeof(ArgumentException).Assembly.Location)]);
        INamedTypeSymbol plain = compilation.GetTypeByMetadataName(typeof(ArgumentException).FullName!)!;

        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            SemanticModel model = compilation.GetSemanticModel(tree);
            foreach (SyntaxNode node in tree.GetRoot().DescendantNodes())
            {
                bool forbidden = node switch
                {
                    BaseObjectCreationExpressionSyntax creation => SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(creation).Type, plain),
                    InvocationExpressionSyntax invocation => IsPlainGuard(model.GetSymbolInfo(invocation)),
                    _ => false
                };
                if (forbidden)
                {
                    yield return $"{tree.FilePath}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
                }
            }
        }

        bool IsPlainGuard(SymbolInfo symbol) => symbol.Symbol is IMethodSymbol method
            ? IsGuard(method)
            : symbol.CandidateSymbols.OfType<IMethodSymbol>().Any(IsGuard);

        // The source scan may lack the assembly defining an argument type. The guard itself is in the runtime.
        bool IsGuard(IMethodSymbol method) => method.Name.StartsWith("ThrowIf", StringComparison.Ordinal)
            && SymbolEqualityComparer.Default.Equals(method.ContainingType, plain);
    }
}
