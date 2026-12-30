using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins which HTTPS addresses name a hosted repository, and the provider, service and locator each one gives.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class HostedRepositoryAddressParserTests
{
    /// <summary>
    /// Reads the owner and the repository of a GitHub address in their own casing, whatever the casing of the
    /// host, without a <c>.git</c> suffix and without the slashes at the end.
    /// </summary>
    [Test]
    [Arguments("https://github.com/Team/Ledger", "Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger.git", "Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger.GIT", "Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger/", "Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger.git//", "Team/Ledger")]
    [Arguments("https://GitHub.COM/Team/Ledger", "Team/Ledger")]
    [Arguments("https://github.com:443/Team/Ledger", "Team/Ledger")]
    [Arguments("https://github.com/Te-am_1.x/Led-ger_2.y", "Te-am_1.x/Led-ger_2.y")]
    [Arguments("https://github.com/%54eam/Ledger", "Team/Ledger")]
    [Arguments("https://github.com/Team/.github", "Team/.github")]
    [Arguments("https://github.com/Team/a.git.b", "Team/a.git.b")]
    [Arguments("https://github.com/Team/repo.wiki.git", "Team/repo.wiki")]
    public async Task TryParse_GitHubRepository_GivesTheServiceAndTheLocator(string address, string locator)
    {
        // Arrange
        var candidate = new Uri(address);

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(parsed).IsEqualTo(new HostedRepositoryAddress("GitHub", new Uri("https://github.com/"), locator));
    }

    /// <summary>
    /// Reads both host forms of an Azure DevOps address, gives the one lower-case address of the organization and
    /// decodes the project and the repository in their own casing.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger", "https://dev.azure.com/northwind/", "Finance/Ledger")]
    [Arguments("https://dev.azure.com/NorthWind-1/Finance/_git/Ledger/", "https://dev.azure.com/northwind-1/", "Finance/Ledger")]
    [Arguments("https://DEV.azure.com:443/northwind/Finance/_git/Ledger", "https://dev.azure.com/northwind/", "Finance/Ledger")]
    [Arguments("https://NorthWind.visualstudio.com/Finance/_git/Ledger", "https://dev.azure.com/northwind/", "Finance/Ledger")]
    [Arguments("https://northwind.visualstudio.com/Finance/_git/Ledger/", "https://dev.azure.com/northwind/", "Finance/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance%20Team/_git/Ledger%20%26%20Stock", "https://dev.azure.com/northwind/", "Finance Team/Ledger & Stock")]
    [Arguments("https://dev.azure.com/northwind/Finance Team/_git/Ledger.git", "https://dev.azure.com/northwind/", "Finance Team/Ledger.git")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/%252e%252e", "https://dev.azure.com/northwind/", "Finance/%2e%2e")]
    [Arguments("https://dev.azure.com/northwind/Finance_Team/_git/_Ledger", "https://dev.azure.com/northwind/", "Finance_Team/_Ledger")]
    public async Task TryParse_AzureDevOpsRepository_GivesTheServiceAndTheLocator(string address, string service, string locator)
    {
        // Arrange
        var candidate = new Uri(address);

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(parsed).IsEqualTo(new HostedRepositoryAddress("AzureDevOps", new Uri(service), locator));
    }

    /// <summary>
    /// Refuses a GitHub address on another host or port, with credentials, a query or a fragment, over another
    /// transport, and one whose path is not exactly an owner and a repository in the characters GitHub allows.
    /// </summary>
    [Test]
    [Arguments("https://github.com.example.test/Team/Ledger")]
    [Arguments("https://www.github.com/Team/Ledger")]
    [Arguments("https://github.com:8443/Team/Ledger")]
    [Arguments("https://user@github.com/Team/Ledger")]
    [Arguments("https://user:word@github.com/Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger?tab=code")]
    [Arguments("https://github.com/Team/Ledger?")]
    [Arguments("https://github.com/Team/Ledger#readme")]
    [Arguments("https://github.com/Team/Ledger#")]
    [Arguments("http://github.com/Team/Ledger")]
    [Arguments("ssh://git@github.com/Team/Ledger")]
    [Arguments("https://github.com/")]
    [Arguments("https://github.com/Team")]
    [Arguments("https://github.com//Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger/pull/42")]
    [Arguments("https://github.com/Team/./Ledger")]
    [Arguments("https://github.com/Other/../Team/Ledger")]
    [Arguments("https://github.com/Other/%2e%2e/Team/Ledger")]
    [Arguments("https://github.com/Team/%2e%2e")]
    [Arguments("https://github.com/Team/Ledger.git.git")]
    [Arguments("https://github.com/Team/Ledger.git.GIT")]
    [Arguments("https://github.com/Team/Ledger.GIT.git")]
    [Arguments("https://github.com/Team/.git")]
    [Arguments("https://github.com/Team/..git")]
    [Arguments("https://github.com/Team/...git")]
    [Arguments("https://github.com/Team/Led%2Fger")]
    [Arguments("https://github.com/Team/Led%20ger")]
    [Arguments("https://github.com/Team/Led~ger")]
    [Arguments("https://github.com/T%C3%A9am/Ledger")]
    public async Task TryParse_OtherGitHubAddress_IsRefused(string address)
    {
        // Arrange
        var candidate = new Uri(address);

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(parsed).IsNull();
    }

    /// <summary>
    /// Refuses an Azure DevOps address on another host or port, with credentials, a query or a fragment, over
    /// another transport, with another path or an empty segment in it, with an organization the service cannot
    /// have, and with a decoded name that is not one segment of a route.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com.example.test/northwind/Finance/_git/Ledger")]
    [Arguments("https://tfs.example.test/northwind/Finance/_git/Ledger")]
    [Arguments("https://ssh.dev.azure.com/v3/northwind/Finance/Ledger")]
    [Arguments("https://northwindvisualstudio.com/Finance/_git/Ledger")]
    [Arguments("https://visualstudio.com/Finance/_git/Ledger")]
    [Arguments("https://nested.northwind.visualstudio.com/Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com:8443/northwind/Finance/_git/Ledger")]
    [Arguments("https://northwind.visualstudio.com:8443/Finance/_git/Ledger")]
    [Arguments("https://user@dev.azure.com/northwind/Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger?version=GBmain")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger#readme")]
    [Arguments("http://dev.azure.com/northwind/Finance/_git/Ledger")]
    [Arguments("ssh://git@ssh.dev.azure.com/v3/northwind/Finance/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_GIT/Ledger")]
    [Arguments("https://dev.azure.com/northwind/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger/pullrequest")]
    [Arguments("https://northwind.visualstudio.com/_git/Ledger")]
    [Arguments("https://northwind.visualstudio.com/Finance/Wiki/Ledger")]
    [Arguments("https://northwind.visualstudio.com/DefaultCollection/Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com//northwind/Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind//Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance//_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git//Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger//")]
    [Arguments("https://northwind.visualstudio.com//Finance/_git/Ledger")]
    [Arguments("https://northwind.visualstudio.com/Finance//_git/Ledger")]
    [Arguments("https://northwind.visualstudio.com/Finance/_git//Ledger")]
    [Arguments("https://northwind.visualstudio.com/Finance/_git/Ledger//")]
    [Arguments("https://dev.azure.com/north_wind/Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/north%20wind/Finance/_git/Ledger")]
    [Arguments("https://north_wind.visualstudio.com/Finance/_git/Ledger")]
    [Arguments("https://northwind@dev.azure.com/northwind/Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/_apis/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/%5Fapis/_git/Ledger")]
    [Arguments("https://northwind.visualstudio.com/_apis/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/%2e%2e")]
    [Arguments("https://dev.azure.com/northwind/%20/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/%20")]
    [Arguments("https://dev.azure.com/northwind/Finance%2FTeam/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Led%2Fger")]
    [Arguments("https://dev.azure.com/northwind/Finance%5CTeam/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Led%5Cger")]
    [Arguments("https://dev.azure.com/northwind/Fin%0Aance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Led%00ger")]
    public async Task TryParse_OtherAzureDevOpsAddress_IsRefused(string address)
    {
        // Arrange
        var candidate = new Uri(address);

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(parsed).IsNull();
    }

    /// <summary>
    /// Refuses an address that was not written the way it is read: with a dot segment that the parsed address has
    /// resolved, a backslash that it reads as a slash, or white space around it that it drops.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/northwind/Other/../Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Other/%2e%2E/Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/./Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger/.")]
    [Arguments("https://northwind.visualstudio.com/Other/../Finance/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance\\_git/Ledger")]
    [Arguments("https:\\\\github.com/Team/Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger ")]
    [Arguments(" https://dev.azure.com/northwind/Finance/_git/Ledger")]
    [Arguments(" https://github.com/Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger ")]
    public async Task TryParse_AddressThatIsReadOtherThanWritten_IsRefused(string address)
    {
        // Arrange
        var candidate = new Uri(address);

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(parsed).IsNull();
    }

    /// <summary>
    /// Refuses an address whose host holds a character that shows nothing and that the parsed address drops, also
    /// at the end of the host and when the path repeats the host that is read.
    /// </summary>
    [Test]
    [Arguments("https://git\u200ehub.com/owner/repo")]
    [Arguments("https://git\u202ehub.com/owner/repo")]
    [Arguments("https://github.com\u200e/owner/repo")]
    [Arguments("https://git\u200ehub.com/github.com/repo")]
    [Arguments("https://dev.azure\u200e.com/northwind/Finance/_git/Ledger")]
    [Arguments("https://north\u200ewind.visualstudio.com/Finance/_git/Ledger")]
    public async Task TryParse_HostThatIsReadOtherThanWritten_IsRefused(string address)
    {
        // Arrange
        var candidate = new Uri(address);

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(parsed).IsNull();
    }

    /// <summary>
    /// Refuses a query and a fragment also in an address that was made without taking its path and query apart,
    /// where the parsed address states no fragment.
    /// </summary>
    [Test]
    [Arguments("https://github.com/Team/Ledger?tab=code")]
    [Arguments("https://github.com/Team/Ledger#readme")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger?version=GBmain")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Ledger#readme")]
    public async Task TryParse_QueryOrFragmentInAnAddressKeptAsWritten_IsRefused(string address)
    {
        // Arrange
        var candidate = new Uri(address, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(parsed).IsNull();
    }

    /// <summary>
    /// Refuses an address that was written with a control character, also where the parsed address drops it. This
    /// pins the refusal and not one rule: wherever the character stands, the rule for white space, for the host or
    /// for a name refuses the address as well.
    /// </summary>
    [Test]
    [Arguments("https://github.com/Team/Led\u0001ger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Led\u007fger")]
    [Arguments("https://github.com/Team/Ledger\n")]
    [Arguments("\thttps://dev.azure.com/northwind/Finance/_git/Ledger")]
    public async Task TryParse_AddressWithAControlCharacter_IsRefused(string address)
    {
        // Arrange
        var candidate = new Uri(address);

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(parsed).IsNull();
    }

    /// <summary>
    /// Answers false, and does not throw, when there is no address or only a relative one.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("Team/Ledger")]
    public async Task TryParse_WithoutAnAbsoluteAddress_IsRefused(string? address)
    {
        // Arrange
        Uri? candidate = address is null ? null : new Uri(address, UriKind.Relative);

        // Act
        bool actual = HostedRepositoryAddressParser.TryParse(candidate, out HostedRepositoryAddress? parsed);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(parsed).IsNull();
    }
}
