using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Pins the accepted Git object ID shapes through the pure <see cref="GitObjectId"/> predicate.
/// </summary>
[Trait("Requirement", "hosted-commit-verification")]
public sealed class GitObjectIdTests
{
    /// <summary>
    /// Full hexadecimal SHA-1 and SHA-256 IDs accept either letter case.
    /// </summary>
    [Theory]
    [InlineData("a123456789012345678901234567890123456789")]
    [InlineData("ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789")]
    public void IsFull_CompleteHexObjectId_ReturnsTrue(string commit)
    {
        Assert.True(GitObjectId.IsFull(commit));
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
    public void IsFull_IncompleteOrMalformedObjectId_ReturnsFalse(string? commit)
    {
        Assert.False(GitObjectId.IsFull(commit));
    }
}
