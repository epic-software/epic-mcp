using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins the accepted Git object ID shapes through the pure <see cref="GitObjectId"/> predicate.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class GitObjectIdTests
{
    private static Func<string?, bool> Sut => GitObjectId.IsFull;

    /// <summary>
    /// Full hexadecimal SHA-1 and SHA-256 IDs accept either letter case.
    /// </summary>
    [Test]
    [Arguments("a123456789012345678901234567890123456789")]
    [Arguments("ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789")]
    public async Task IsFull_CompleteHexObjectId_ReturnsTrue(string commit)
    {
        // Arrange

        // Act
        var actual = Sut(commit);

        // Assert
        await Assert.That(actual).IsTrue();
    }

    /// <summary>
    /// Missing, abbreviated and malformed values cannot select an exact Git object.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("a123456")]
    [Arguments("z123456789012345678901234567890123456789")]
    [Arguments("a123456789012345678901234567890123456789 ")]
    public async Task IsFull_IncompleteOrMalformedObjectId_ReturnsFalse(string? commit)
    {
        // Arrange

        // Act
        var actual = Sut(commit);

        // Assert
        await Assert.That(actual).IsFalse();
    }
}
