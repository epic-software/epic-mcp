using Epic.Workspace.Domain;

namespace Epic.Domain.Tests;

/// <summary>
/// Pins stable repository matching through pure <see cref="RepositoryIdentity"/> values.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class RepositoryIdentityTests
{
    private RepositoryIdentity Sut { get; } = new("github", "https://github.com/original", "784");

    /// <summary>
    /// An owner transfer preserves the native identity within the selected provider connection.
    /// </summary>
    [Test]
    public async Task HasSameNativeId_SameProviderIdAfterOwnerTransfer_Matches()
    {
        // Arrange
        var transferred = new RepositoryIdentity("github", "https://github.com/current", "784");

        // Act
        var actual = Sut.HasSameNativeId(transferred);

        // Assert
        await Assert.That(actual).IsTrue();
    }

    /// <summary>
    /// Both the provider and its native ID must match.
    /// </summary>
    [Test]
    [Arguments("ado", "784")]
    [Arguments("github", "916")]
    public async Task HasSameNativeId_ProviderOrNativeIdDiffers_DoesNotMatch(string provider, string id)
    {
        // Arrange
        var another = new RepositoryIdentity(provider, "organization", id);

        // Act
        var actual = Sut.HasSameNativeId(another);

        // Assert
        await Assert.That(actual).IsFalse();
    }

    /// <summary>
    /// An unresolved repository cannot match the retained identity.
    /// </summary>
    [Test]
    public async Task HasSameNativeId_IdentityIsUnresolved_DoesNotMatch()
    {
        // Arrange

        // Act
        var actual = Sut.HasSameNativeId(null);

        // Assert
        await Assert.That(actual).IsFalse();
    }
}
