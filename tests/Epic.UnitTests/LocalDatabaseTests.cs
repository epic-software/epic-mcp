using Epic.Infra.Sqlite;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;

namespace Epic.UnitTests;

/// <summary>
/// Checks how the database path of an installation is read at start.
/// </summary>
/// <remarks>
/// The path comes from the reader that the program passes, so each test names a path without changing the process.
/// </remarks>
public sealed class LocalDatabaseTests
{
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task ReadPath_NoConfiguredPath_GivesTheDefaultDatabaseOfTheUser(string? configured)
    {
        // Arrange
        string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic", "epic.db");

        // Act
        string actual = LocalDatabase.ReadPath(Variable(configured));

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    [Test]
    public async Task ReadPath_AbsolutePath_GivesThatPathInFull()
    {
        // Arrange
        string folder = Path.Combine(Path.GetTempPath(), "epic-unit");
        string configured = Path.Combine(folder, "nested", "..", "epic.db");

        // Act
        string actual = LocalDatabase.ReadPath(Variable(configured));

        // Assert
        await Assert.That(actual).IsEqualTo(Path.Combine(folder, "epic.db"));
    }

    /// <summary>
    /// A relative path would be resolved against the folder a client happened to start the process in.
    /// </summary>
    [Test]
    public async Task ReadPath_RelativePath_StopsTheStartAndNamesTheVariable()
    {
        // Act
        Action act = () => LocalDatabase.ReadPath(Variable(Path.Combine("data", "epic.db")));

        // Assert
        ModuleException failure = (await Assert.That(act).ThrowsExactly<ModuleException>())!;
        await Assert.That((failure.Code, failure.Message.Contains(EpicDatabase.PathVariable, StringComparison.Ordinal))).IsEqualTo(("MOD003", true));
    }

    // Answers the database variable only: a read of any other setting fails the test.
    private static Func<string, string?> Variable(string? value) => name =>
        name == EpicDatabase.PathVariable ? value : throw new InvalidOperationException($"Unexpected setting {name}.");
}
