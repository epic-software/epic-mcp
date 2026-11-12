using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "workspace-ef-persistence")]
public sealed class WorkspaceSqlPolicyTests
{
    [Fact]
    public void WorkspaceProjects_ContainNoDirectSqlExecution()
    {
        var forbidden = new Regex(@"\b(CreateCommand|CommandText|ExecuteSql\w*|SqlQuery\w*|FromSql\w*|ExecuteReader\w*|ExecuteScalar\w*|ExecuteNonQuery\w*|SqliteCommand|DbCommand)\b",
            RegexOptions.CultureInvariant);
        var failures = WorkspaceFiles().Where(path => Path.GetExtension(path) == ".cs")
            .SelectMany(path => File.ReadLines(path).Select((line, index) => new { Path = path, Line = index + 1, Text = line }))
            .Where(row => forbidden.IsMatch(row.Text))
            .Select(row => $"{Path.GetRelativePath(ServerProcess.Repository, row.Path)}:{row.Line}: {row.Text.Trim()}");
        Assert.Empty(failures);
    }

    [Fact]
    public void ReviewInventory_CoversEveryWorkspaceFileAtItsReviewedContent()
    {
        var inventory = File.ReadAllLines(Path.Combine(ServerProcess.Repository, "docs", "workspace-sql-review.csv"))
            .Skip(1).Select(line => line.Split(',')).ToArray();
        var files = WorkspaceFiles().Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(files.Select(path => Path.GetRelativePath(ServerProcess.Repository, path).Replace('\\', '/')),
            inventory.Select(row => row[0]).Order(StringComparer.Ordinal));
        foreach (var row in inventory)
        {
            Assert.Equal("Reviewed", row[1]);
            var path = Path.Combine(ServerProcess.Repository, row[0]);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), row[3]);
        }
    }

    private static IEnumerable<string> WorkspaceFiles() =>
        Directory.EnumerateDirectories(Path.Combine(ServerProcess.Repository, "src"), "Epic.Workspace*")
            .Where(directory => Directory.EnumerateFiles(directory, "*.csproj").Any())
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            .Where(path => !Path.GetRelativePath(ServerProcess.Repository, path).Split(Path.DirectorySeparatorChar)
                .Any(segment => segment is "bin" or "obj"));
}
