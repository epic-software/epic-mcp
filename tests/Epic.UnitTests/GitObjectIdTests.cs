using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins admission and canonical casing through the <see cref="GitObjectId"/> value object without provider dependencies.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class GitObjectIdTests
{
    /// <summary>
    /// Full hexadecimal SHA-1 and SHA-256 IDs accept either letter case.
    /// </summary>
    [Test]
    [Arguments("a123456789012345678901234567890123456789", "a123456789012345678901234567890123456789")]
    [Arguments("ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789",
        "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    public async Task TryParse_CompleteHexObjectId_ReturnsLowercaseValue(string commit, string expected)
    {
        bool parsed = GitObjectId.TryParse(commit, out GitObjectId? objectId);

        await Assert.That(parsed).IsTrue();
        await Assert.That(objectId).IsNotNull();
        await Assert.That(objectId.Value).IsEqualTo(expected);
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
    public async Task TryParse_IncompleteOrMalformedObjectId_RejectsValue(string? commit)
    {
        bool parsed = GitObjectId.TryParse(commit, out GitObjectId? objectId);

        await Assert.That(parsed).IsFalse();
        await Assert.That(objectId).IsNull();
    }
}
