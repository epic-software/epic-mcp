using Epic.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Epic.Architecture.Tests;

/// <summary>
/// Keeps extension methods where a reader looks for them: in a class named after the type it extends, alone in a
/// file of its own name, in the folder Extensions of its project.
/// </summary>
[Property("Requirement", "source-layout")]
public sealed class ExtensionClassTests
{
    private const string Folder = "Extensions";

    private static string Sut => RepositoryPaths.Root;

    /// <summary>
    /// Requires that a class with an extension method is named after the one type it extends, holds extension
    /// methods only, and is the only type of a file of its own name in the folder Extensions. A project is added
    /// here when its extension classes follow the rule.
    /// </summary>
    /// <param name="project">Name of a project that follows the rule.</param>
    [Test]
    [Arguments("Epic.Requests")]
    [Arguments("Epic.Index")]
    [Arguments("Epic.Modules.Index")]
    public async Task ExtensionClass_IsNamedAfterTheTypeItExtendsAndAloneInItsFileInTheExtensionsFolder(string project)
    {
        // Arrange
        string root = Path.Combine(Sut, "src", project);

        // Act
        SourceFile[] files = [.. SourceFiles(root)];
        string[] classes = [.. files.SelectMany(ExtensionClasses).Select(type => type.Identifier.Text)];
        string[] faults = [.. files.SelectMany(Faults).Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(classes).IsNotEmpty();
        await Assert.That(faults).IsEmpty();
    }

    // Says in a sentence each thing that is wrong with the extension classes of one file, and with a file that sits
    // in the folder and holds no extension class.
    private static IEnumerable<string> Faults(SourceFile file)
    {
        BaseTypeDeclarationSyntax[] types = [.. file.Unit.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()];
        ClassDeclarationSyntax[] classes = [.. ExtensionClasses(file)];
        bool inFolder = file.Relative.Split('/').SkipLast(1).Contains(Folder, StringComparer.Ordinal);
        if (inFolder && classes.Length == 0)
        {
            yield return $"{file.Relative} is in the folder {Folder} and holds no extension class.";
        }

        foreach (ClassDeclarationSyntax type in classes)
        {
            string name = type.Identifier.Text;
            string[] extended = [.. type.Members.OfType<MethodDeclarationSyntax>().Where(IsExtension).Select(Extended).Distinct(StringComparer.Ordinal)];
            if (extended.Length != 1 || !string.Equals(name, extended[0] + Folder, StringComparison.Ordinal))
            {
                yield return $"{file.Relative}: {name} is not named after the one type it extends ({string.Join(", ", extended)}).";
            }

            if (type.Members.Any(member => member is not MethodDeclarationSyntax method || !IsExtension(method)))
            {
                yield return $"{file.Relative}: {name} holds a member that is not an extension method.";
            }

            if (!inFolder || !string.Equals(Path.GetFileNameWithoutExtension(file.Relative), name, StringComparison.Ordinal))
            {
                yield return $"{file.Relative}: {name} is not in {Folder}/{name}.cs.";
            }

            if (types.Length != 1)
            {
                yield return $"{file.Relative}: {name} shares its file with another type.";
            }
        }
    }

    private static IEnumerable<ClassDeclarationSyntax> ExtensionClasses(SourceFile file) =>
        file.Unit.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(type => type.Members.OfType<MethodDeclarationSyntax>().Any(IsExtension));

    private static bool IsExtension(MethodDeclarationSyntax method) =>
        method.ParameterList.Parameters.FirstOrDefault() is { } first && first.Modifiers.Any(SyntaxKind.ThisKeyword);

    private static string Extended(MethodDeclarationSyntax method) => NameOf(method.ParameterList.Parameters[0].Type!);

    // The name of a type as a class name can carry it: without its namespace, its type arguments and its nullable mark.
    private static string NameOf(TypeSyntax type) => type switch
    {
        NullableTypeSyntax nullable => NameOf(nullable.ElementType),
        QualifiedNameSyntax qualified => NameOf(qualified.Right),
        GenericNameSyntax generic => generic.Identifier.Text,
        IdentifierNameSyntax identifier => identifier.Identifier.Text,
        _ => type.ToString()
    };

    private static IEnumerable<SourceFile> SourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(file => (Full: file, Relative: Path.GetRelativePath(root, file).Replace('\\', '/')))
            .Where(file => !file.Relative.StartsWith("bin/", StringComparison.Ordinal) && !file.Relative.StartsWith("obj/", StringComparison.Ordinal))
            .Select(file => new SourceFile(file.Relative, CSharpSyntaxTree.ParseText(File.ReadAllText(file.Full)).GetCompilationUnitRoot()));

    private sealed record SourceFile(string Relative, CompilationUnitSyntax Unit);
}
