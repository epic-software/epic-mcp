using Epic.Workspace.Domain;
using Xunit;

namespace Epic.Domain.Tests;

/// <summary>
/// Pins stable repository matching through pure <see cref="RepositoryIdentity"/> values.
/// </summary>
[Trait("Requirement", "hosted-commit-verification")]
public sealed class RepositoryIdentityTests
{
    private static readonly RepositoryIdentity s_retained = new("github", "https://github.com/original", "784");

    /// <summary>
    /// An owner transfer preserves the native identity within the selected provider connection.
    /// </summary>
    [Fact]
    public void HasSameNativeId_SameProviderIdAfterOwnerTransfer_Matches()
    {
        var transferred = new RepositoryIdentity("github", "https://github.com/current", "784");

        Assert.True(s_retained.HasSameNativeId(transferred));
    }

    /// <summary>
    /// Both the provider and its native ID must match.
    /// </summary>
    [Theory]
    [InlineData("ado", "784")]
    [InlineData("github", "916")]
    public void HasSameNativeId_ProviderOrNativeIdDiffers_DoesNotMatch(string provider, string id)
    {
        var another = new RepositoryIdentity(provider, "organization", id);

        Assert.False(s_retained.HasSameNativeId(another));
    }

    /// <summary>
    /// An unresolved repository cannot match the retained identity.
    /// </summary>
    [Fact]
    public void HasSameNativeId_IdentityIsUnresolved_DoesNotMatch()
    {
        Assert.False(s_retained.HasSameNativeId(null));
    }
}
