using Epic.Connectors.Ado;
using Epic.Connectors.GitHub;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins which Git origins the two connectors read as a hosted repository, in the HTTPS and the SSH forms, and
/// the parts each origin gives.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class HostedRepositoryOriginTests
{
    /// <summary>
    /// Reads the HTTPS form and the two SSH forms of a GitHub origin, with a user name that Git may have written
    /// and with the default port of the transport.
    /// </summary>
    [Test]
    [Arguments("https://github.com/Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger.git/")]
    [Arguments("https://user:word@github.com/Team/Ledger.git")]
    [Arguments("HTTPS://GITHUB.COM:443/Team/Ledger")]
    [Arguments("git@github.com:Team/Ledger.git")]
    [Arguments("GIT@GitHub.com:Team/Ledger")]
    [Arguments("ssh://git@github.com/Team/Ledger.git")]
    [Arguments("ssh://github.com:22/Team/Ledger")]
    public async Task GitHubOrigin_InASupportedForm_GivesItsOwnerAndRepository(string origin)
    {
        // Act
        bool actual = GitHubRepositoryAddress.TryParse(origin, out GitHubRepositoryAddress? address);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(address!.Owner).IsEqualTo("Team");
        await Assert.That(address.Repository).IsEqualTo("Ledger");
    }

    /// <summary>
    /// Refuses a GitHub origin on a lookalike host, another port or transport, and one whose path is not exactly
    /// an owner and a repository, before the parsed address can resolve a dot segment.
    /// </summary>
    [Test]
    [Arguments("git@github.com.example.test:Team/Ledger.git")]
    [Arguments("ssh://git@ssh.github.com/Team/Ledger")]
    [Arguments("ssh://git@github.com:2222/Team/Ledger")]
    [Arguments("https://github.com:22/Team/Ledger")]
    [Arguments("git://github.com/Team/Ledger")]
    [Arguments("git@github.com:Team")]
    [Arguments("git@github.com:Team/Ledger/extra")]
    [Arguments("git@github.com:Other/../Team/Ledger")]
    [Arguments("git@github.com:Team/%2e%2e")]
    [Arguments("git@github.com:Team/Ledger.git.git")]
    [Arguments("ssh://git@github.com/Team/./Ledger")]
    [Arguments("ssh://git@github.com/Team/Led%2Fger")]
    [Arguments("ssh://git@github.com/Team/Ledger?ref=main")]
    [Arguments("ssh://git@github.com/Team/Ledger#readme")]
    [Arguments("https://github.com?/Team/Ledger")]
    [Arguments("https://github.com#/Team/Ledger")]
    [Arguments("https://github.com/Team/Ledger ")]
    [Arguments("git@github.com:Team/Ledger.GIT.git")]
    [Arguments("Team/Ledger")]
    [Arguments(" ")]
    [Arguments(null)]
    public async Task GitHubOrigin_InAnotherForm_IsRefused(string? origin)
    {
        // Act
        bool actual = GitHubRepositoryAddress.TryParse(origin, out GitHubRepositoryAddress? address);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(address).IsNull();
    }

    /// <summary>
    /// Reads the two HTTPS forms and the two SSH forms of an Azure DevOps origin, keeps the host form and the
    /// casing of the organization, and decodes the names. An organization and a name can hold characters here
    /// that the address of a workspace connection refuses.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/NorthWind/Finance/_git/Ledger", "https://dev.azure.com/NorthWind", "Finance", "Ledger")]
    [Arguments("https://user:word@dev.azure.com/northwind/Finance%20Team/_git/Ledger/", "https://dev.azure.com/northwind", "Finance Team", "Ledger")]
    [Arguments("https://NorthWind.visualstudio.com/Finance/_git/Ledger%20Book", "https://northwind.visualstudio.com/", "Finance", "Ledger Book")]
    [Arguments("git@ssh.dev.azure.com:v3/NorthWind/Finance%20Team/Ledger", "https://dev.azure.com/NorthWind", "Finance Team", "Ledger")]
    [Arguments("GIT@SSH.dev.azure.com:V3/northwind/Finance/Ledger", "https://dev.azure.com/northwind", "Finance", "Ledger")]
    [Arguments("ssh://git@ssh.dev.azure.com/v3/northwind/Finance/Ledger", "https://dev.azure.com/northwind", "Finance", "Ledger")]
    [Arguments("https://dev.azure.com/north_wind/Finance/_git/Ledger", "https://dev.azure.com/north_wind", "Finance", "Ledger")]
    [Arguments("https://dev.azure.com/north%20wind/Finance/_git/Ledger", "https://dev.azure.com/north%20wind", "Finance", "Ledger")]
    [Arguments("https://dev.azure.com/northwind/Finance%2FTeam/_git/Led%5Cger", "https://dev.azure.com/northwind", "Finance/Team", "Led\\ger")]
    [Arguments("https://dev.azure.com/northwind/Finance/_git/Led%0Ager", "https://dev.azure.com/northwind", "Finance", "Led\nger")]
    public async Task AzureDevOpsOrigin_InASupportedForm_GivesItsOrganizationProjectAndRepository(string origin, string organization,
        string project, string repository)
    {
        // Act
        bool actual = AdoRepositoryAddress.TryParse(origin, out AdoRepositoryAddress? address);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(address!.OrganizationUrl.AbsoluteUri).IsEqualTo(organization);
        await Assert.That(address.Project).IsEqualTo(project);
        await Assert.That(address.Repository).IsEqualTo(repository);
    }

    /// <summary>
    /// Refuses an Azure DevOps origin on a lookalike host, over another transport or port of SSH, with another
    /// path, and with a name that is blank.
    /// </summary>
    [Test]
    [Arguments("git@ssh.dev.azure.com.example.test:v3/northwind/Finance/Ledger")]
    [Arguments("https://ssh.dev.azure.com/v3/northwind/Finance/Ledger")]
    [Arguments("https://northwindvisualstudio.com/Finance/_git/Ledger")]
    [Arguments("https://nested.northwind.visualstudio.com/Finance/_git/Ledger")]
    [Arguments("ssh://git@ssh.dev.azure.com:22/v3/northwind/Finance/Ledger")]
    [Arguments("ssh://git@dev.azure.com/northwind/Finance/_git/Ledger")]
    [Arguments("http://northwind.visualstudio.com/Finance/_git/Ledger")]
    [Arguments("git@ssh.dev.azure.com:v2/northwind/Finance/Ledger")]
    [Arguments("ssh://git@ssh.dev.azure.com/v3/northwind/Finance/Ledger/extra")]
    [Arguments("https://dev.azure.com/northwind/Finance/_GIT/Ledger")]
    [Arguments("https://northwind.visualstudio.com/_git/Ledger")]
    [Arguments("https://dev.azure.com/northwind/%20/_git/Ledger")]
    [Arguments("https://northwind.visualstudio.com/Finance/_git/%20")]
    [Arguments(" ")]
    [Arguments(null)]
    public async Task AzureDevOpsOrigin_InAnotherForm_IsRefused(string? origin)
    {
        // Act
        bool actual = AdoRepositoryAddress.TryParse(origin, out AdoRepositoryAddress? address);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(address).IsNull();
    }

    /// <summary>
    /// Reads an address without the domain of Azure DevOps in front of its project only on a host that is one
    /// organization below <c>visualstudio.com</c>. This is asked of the origin itself, because the connector and
    /// the reader of a typed address each refuse another host once more.
    /// </summary>
    [Test]
    [Arguments("northwind.visualstudio.com", true, "northwind.visualstudio.com")]
    [Arguments("tfs.example.test", false, null)]
    [Arguments("a.b.visualstudio.com", false, null)]
    [Arguments("visualstudio.com", false, null)]
    [Arguments("northwindvisualstudio.com", false, null)]
    [Arguments("northwind.visualstudio.com.example.test", false, null)]
    public async Task AzureDevOpsOrigin_OnAHostOfItsOwn_IsReadOnlyBelowTheOlderDomain(string host, bool expected, string? organizationHost)
    {
        // Act
        bool actual = AzureDevOpsOrigin.TryParse("https://" + host + "/Finance/_git/Ledger", out AzureDevOpsOrigin? origin);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
        await Assert.That(origin?.OrganizationUrl.Host).IsEqualTo(organizationHost);
    }

    /// <summary>
    /// Gives no service address for a host that is not one organization below <c>visualstudio.com</c>.
    /// </summary>
    [Test]
    [Arguments("https://a.b.visualstudio.com/")]
    [Arguments("https://visualstudio.com/")]
    [Arguments("https://northwindvisualstudio.com/")]
    public async Task AzureDevOpsService_OnAnotherHost_HasNoAddress(string address)
    {
        // Act
        Uri? actual = HostedServiceAddress.Normalize("AzureDevOps", new Uri(address));

        // Assert
        await Assert.That(actual).IsNull();
    }

    /// <summary>
    /// Admits a decoded Azure DevOps name for a route only when it stays one segment there. The hosted reads ask
    /// this of a locator and of a name the provider states, which no address has parsed before.
    /// </summary>
    [Test]
    [Arguments("Finance Team", true)]
    [Arguments("..Ledger", true)]
    [Arguments("", false)]
    [Arguments(" ", false)]
    [Arguments(".", false)]
    [Arguments("..", false)]
    [Arguments("Finance/Team", false)]
    [Arguments("Finance\\Team", false)]
    [Arguments("Finance\u007f", false)]
    public async Task AzureDevOpsName_ForARoute_IsOneSegment(string name, bool expected)
    {
        // Act
        bool actual = AzureDevOpsOrigin.IsValidSegment(name);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// Admits a decoded name as a project only when it is one segment that does not begin with an underscore, which
    /// Azure DevOps keeps for its own routes. An underscore further on belongs to the name.
    /// </summary>
    [Test]
    [Arguments("Finance Team", true)]
    [Arguments("Finance_Team", true)]
    [Arguments("Finance_", true)]
    [Arguments("_Finance", false)]
    [Arguments("_apis", false)]
    [Arguments("_", false)]
    [Arguments("", false)]
    [Arguments("..", false)]
    [Arguments("Finance/Team", false)]
    public async Task AzureDevOpsProject_ForARoute_IsOneSegmentWithoutALeadingUnderscore(string name, bool expected)
    {
        // Act
        bool actual = AzureDevOpsOrigin.IsValidProject(name);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }
}
