using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Epic.Testing;

namespace Epic.Architecture.Tests;

/// <summary>
/// Checks compiled SQL API references so comments, aliases and file edits do not determine the result.
/// </summary>
[Property("Requirement", "workspace-ef-persistence")]
public sealed class WorkspaceSqlPolicyTests
{
    private static string Sut => RepositoryPaths.Root;

    /// <summary>
    /// Keeps Workspace runtime statements on EF while allowing SQL constraint expressions in mappings.
    /// </summary>
    [Test]
    public async Task WorkspaceAssemblies_DoNotReferenceDirectSqlExecutionApis()
    {
        // Arrange

        // Act
        string[] projects = Directory.EnumerateDirectories(Path.Combine(Sut, "src"), "Epic.Workspace*")
            .Where(directory => File.Exists(Path.Combine(directory, Path.GetFileName(directory) + ".csproj")))
            .Select(directory => Path.GetFileName(directory))
            .ToArray();

        // Assert
        await Assert.That(projects).IsNotEmpty();
        foreach (string project in projects)
        {
            var assembly = System.Reflection.Assembly.Load(project);
            IReadOnlyList<string> references = DirectSqlReferences(assembly.Location);
            await Assert.That(references.Count == 0).IsTrue().Because($"{project} references direct SQL APIs:{Environment.NewLine}{string.Join(Environment.NewLine, references)}");
        }
    }

    private static IReadOnlyList<string> DirectSqlReferences(string assemblyPath)
    {
        using FileStream stream = File.OpenRead(assemblyPath);
        using var executable = new PEReader(stream);
        MetadataReader metadata = executable.GetMetadataReader();
        var references = new HashSet<string>(StringComparer.Ordinal);

        foreach (TypeReferenceHandle handle in metadata.TypeReferences)
        {
            TypeReference type = metadata.GetTypeReference(handle);
            string name = metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name);
            if (name is "Microsoft.Data.Sqlite.SqliteCommand" or "System.Data.Common.DbCommand" or "System.Data.IDbCommand")
            {
                references.Add(name);
            }
        }

        foreach (MemberReferenceHandle handle in metadata.MemberReferences)
        {
            MemberReference member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference)
            {
                continue;
            }

            TypeReference type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            string declaringType = metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name);
            string method = metadata.GetString(member.Name);
            bool executesSql = declaringType == "Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions"
                && (method.StartsWith("ExecuteSql", StringComparison.Ordinal) || method.StartsWith("SqlQuery", StringComparison.Ordinal));
            bool queriesSql = declaringType == "Microsoft.EntityFrameworkCore.RelationalQueryableExtensions"
                && method.StartsWith("FromSql", StringComparison.Ordinal);

            if (executesSql || queriesSql)
            {
                references.Add(declaringType + "." + method);
            }
        }

        return references.Order(StringComparer.Ordinal).ToArray();
    }
}
