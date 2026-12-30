using Epic.Workspace.Data.Providers;

namespace Epic.UnitTests;

/// <summary>
/// Pins that a branch name is admitted only as well-formed text. The names of a provider and the reference of a
/// caller are both checked here.
/// </summary>
public sealed class GitBranchNameTests
{
    /// <summary>
    /// Admits a whole surrogate pair wherever it stands and refuses one half, also beside another half or a
    /// character that does not complete it. The code units are numbers, because metadata cannot hold half a pair.
    /// </summary>
    [Test]
    [Arguments(new[] { 0xD83D, 0xDE80 }, true)]
    [Arguments(new[] { 0xD83D, 0xDE80, 'a' }, true)]
    [Arguments(new[] { 0xD83D, 0xDE80, 0xD83D, 0xDE80 }, true)]
    [Arguments(new[] { 0xFFFD }, true)]
    [Arguments(new[] { 0xD83D }, false)]
    [Arguments(new[] { 0xDE80 }, false)]
    [Arguments(new[] { 0xD83D, 'a' }, false)]
    [Arguments(new[] { 0xDE80, 0xD83D }, false)]
    [Arguments(new[] { 0xD83D, 0xDE80, 0xDE80 }, false)]
    public async Task IsValid_NameWithSurrogates_AdmitsOnlyWholePairs(int[] codeUnits, bool expected)
    {
        // Arrange
        string name = "refs/heads/a" + string.Concat(codeUnits.Select(unit => (char)unit));

        // Act
        bool actual = GitBranchName.IsValid(name);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }
}
