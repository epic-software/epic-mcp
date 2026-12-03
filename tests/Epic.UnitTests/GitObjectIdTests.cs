using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Pins admission and canonical casing through the <see cref="GitObjectId"/> value object without provider dependencies.
/// </summary>
[Trait("Requirement", "hosted-commit-verification")]
public sealed class GitObjectIdTests
{
    /// <summary>
    /// Full hexadecimal SHA-1 and SHA-256 IDs accept either letter case.
    /// </summary>
    [Theory]
    [InlineData("a123456789012345678901234567890123456789", "a123456789012345678901234567890123456789")]
    [InlineData("ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789",
        "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    public void TryParse_CompleteHexObjectId_ReturnsLowercaseValue(string commit, string expected)
    {
        bool parsed = GitObjectId.TryParse(commit, out GitObjectId? objectId);

        Assert.True(parsed);
        Assert.NotNull(objectId);
        Assert.Equal(expected, objectId.Value);
    }

    /// <summary>
    /// Missing, abbreviated and malformed values cannot select an exact Git object.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a123456")]
    [InlineData("z123456789012345678901234567890123456789")]
    [InlineData("a123456789012345678901234567890123456789 ")]
    public void TryParse_IncompleteOrMalformedObjectId_RejectsValue(string? commit)
    {
        bool parsed = GitObjectId.TryParse(commit, out GitObjectId? objectId);

        Assert.False(parsed);
        Assert.Null(objectId);
    }
}
