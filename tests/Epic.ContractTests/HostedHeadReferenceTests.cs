using System.Net;
using System.Text;
using System.Text.Json;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Verifies which reference a caller may pass to read the head of a hosted branch, and that a refused one
/// reaches neither the credential source nor a provider.
/// </summary>
public sealed class HostedHeadReferenceTests
{
    private const string Token = "workspace-fixture";
    private const string Head = "1111111111111111111111111111111111111111";
    private const string Branch = "refs/heads/feature/a#b";
    private const string AdoId = "10000000-0000-0000-0000-000000000001";

    private static readonly Guid s_workspace = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly WorkspaceProviderConnection s_gitHub =
        new(Guid.Parse("30000000-0000-0000-0000-000000000003"), s_workspace, "GitHub", new("https://github.com"));
    private static readonly WorkspaceProviderConnection s_ado =
        new(Guid.Parse("40000000-0000-0000-0000-000000000004"), s_workspace, "AzureDevOps", new("https://dev.azure.com/approved"));
    private static readonly ResolvedHostedRepository s_gitHubRepository =
        new(new("github", "https://github.com/owner", "42"), "Owner/ledger", "ledger", new("https://github.com/Owner/ledger.git"));
    private static readonly ResolvedHostedRepository s_adoRepository =
        new(new("ado", "https://dev.azure.com/approved", AdoId), "Finance/Ledger", "Ledger", new("https://dev.azure.com/approved/Finance/_git/Ledger"));

    /// <summary>
    /// Refuses a reference that would leave the branches of the repository, one that is not a branch in full and
    /// one that Git cannot hold, before a credential is asked for and before anything is sent.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task ReadHead_OfAReferenceThatIsNoBranch_IsRefusedBeforeAnythingIsAsked(
        [Matrix("GitHub", "AzureDevOps")] string provider,
        [Matrix("refs/heads/../../x", "refs/heads/a/../b", "refs/heads/a..b", "refs/tags/v1", "refs/pull/1/head", "heads/main", "main", "", null,
            "refs/heads/a\nb", "refs/heads/a\\b", "refs/heads/a b", "refs/heads/.hidden", "refs/heads/x.lock", "refs/heads/",
            "refs/heads/a//b", "REFS/HEADS/main")] string? reference,
        CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<string>();
        int asked = 0;
        var credentials = new FixedProviderCredentials(() =>
        {
            asked++;
            return Token;
        });
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent.Add(request.RequestUri!.AbsoluteUri);
            return Json("{}");
        }), credentials);
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            services.Reader.ReadHeadAsync(connection, repository, reference!, cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).Contains("refs/heads/main", StringComparison.Ordinal);
        await Assert.That(asked).IsEqualTo(0);
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Reads a branch whose name has a slash and a character that an address reserves, from the one address that
    /// names it, with the credential of the workspace.
    /// </summary>
    [Test]
    [Arguments("GitHub", "https://api.github.com/repositories/42/git/ref/heads/feature/a%23b")]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved/_apis/git/repositories/" + AdoId
        + "/refs?api-version=7.1&filter=heads%2Ffeature%2Fa%23b&$top=1000")]
    public async Task ReadHead_OfABranchThatNeedsEscaping_IsReadFromItsOwnAddress(string provider, string address, CancellationToken cancellationToken)
    {
        // Arrange
        var sent = new List<(string Address, bool Authorized)>();
        int asked = 0;
        var credentials = new FixedProviderCredentials(() =>
        {
            asked++;
            return Token;
        });
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization is not null));
            return Json(provider == "GitHub"
                ? $$$"""{"ref":"{{{Branch}}}","object":{"sha":"{{{Head}}}"}}"""
                : $$$"""{"value":[{"name":"{{{Branch}}}","objectId":"{{{Head}}}"}]}""");
        }), credentials);
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);

        // Act
        string head = await services.Reader.ReadHeadAsync(connection, repository, Branch, cancellationToken);

        // Assert
        await Assert.That(head).IsEqualTo(Head);
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(sent).IsEquivalentTo(new[] { (address, true) }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses a branch with half of a surrogate pair in its name, which would be sent as another name.
    /// </summary>
    [Test]
    [Arguments("GitHub", 0xD800)]
    [Arguments("GitHub", 0xDC00)]
    [Arguments("AzureDevOps", 0xD800)]
    [Arguments("AzureDevOps", 0xDC00)]
    public async Task ReadHead_OfABranchWithALoneSurrogate_IsRefusedBeforeAnythingIsAsked(string provider, int codeUnit,
        CancellationToken cancellationToken)
    {
        // Arrange
        string reference = "refs/heads/a" + (char)codeUnit;

        // Act
        (WorkspaceProviderException? failure, _, int asked, List<string> sent) = await ReadAsync(provider, reference, cancellationToken);

        // Assert
        await Assert.That(failure?.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(asked).IsEqualTo(0);
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Reads a branch whose name has a character outside the basic plane, which a whole surrogate pair writes.
    /// </summary>
    [Test]
    [Arguments("GitHub", "https://api.github.com/repositories/42/git/ref/heads/%F0%9F%9A%80")]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved/_apis/git/repositories/" + AdoId
        + "/refs?api-version=7.1&filter=heads%2F%F0%9F%9A%80&$top=1000")]
    public async Task ReadHead_OfABranchWithASurrogatePair_IsReadFromItsOwnAddress(string provider, string address, CancellationToken cancellationToken)
    {
        // Act
        (WorkspaceProviderException? failure, string? head, int asked, List<string> sent) =
            await ReadAsync(provider, "refs/heads/\U0001F680", cancellationToken);

        // Assert
        await Assert.That(failure).IsNull();
        await Assert.That(head).IsEqualTo(Head);
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(sent).IsEquivalentTo(new[] { address }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reads a reference of 1,024 characters from the one address that names it in full.
    /// </summary>
    [Test]
    [Arguments("GitHub", "https://api.github.com/repositories/42/git/ref/heads/", "")]
    [Arguments("AzureDevOps", "https://dev.azure.com/approved/_apis/git/repositories/" + AdoId + "/refs?api-version=7.1&filter=heads%2F", "&$top=1000")]
    public async Task ReadHead_OfTheLongestReference_IsRead(string provider, string beforeName, string afterName, CancellationToken cancellationToken)
    {
        // Arrange
        string reference = "refs/heads/".PadRight(1024, 'a');
        string address = beforeName + new string('a', 1013) + afterName;

        // Act
        (WorkspaceProviderException? failure, string? head, int asked, List<string> sent) = await ReadAsync(provider, reference, cancellationToken);

        // Assert
        await Assert.That(failure).IsNull();
        await Assert.That(head).IsEqualTo(Head);
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(sent).IsEquivalentTo(new[] { address }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Refuses a reference of 1,025 characters.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task ReadHead_OfALongerReference_IsRefusedBeforeAnythingIsAsked(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        string reference = "refs/heads/".PadRight(1025, 'a');

        // Act
        (WorkspaceProviderException? failure, _, int asked, List<string> sent) = await ReadAsync(provider, reference, cancellationToken);

        // Assert
        await Assert.That(failure?.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure!.Message).Contains("1,024", StringComparison.Ordinal);
        await Assert.That(asked).IsEqualTo(0);
        await Assert.That(sent).IsEmpty();
    }

    /// <summary>
    /// Refuses a call without a repository as a mistake of the calling code, before a credential is asked for.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task ReadHead_WithoutARepository_IsRefused(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        int asked = 0;
        var credentials = new FixedProviderCredentials(() =>
        {
            asked++;
            return Token;
        });
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ => Json("{}")), credentials);
        (WorkspaceProviderConnection connection, _) = Target(provider);

        // Act
        ArgumentNullException? failure = await Assert.That(() =>
            services.Reader.ReadHeadAsync(connection, null!, Branch, cancellationToken)).ThrowsExactly<ArgumentNullException>();

        // Assert
        await Assert.That(failure!.ParamName).IsEqualTo("repository");
        await Assert.That(asked).IsEqualTo(0);
    }

    /// <summary>
    /// Reads the head of a reference from a provider that holds every branch, and tells what was asked and sent.
    /// </summary>
    private static async Task<(WorkspaceProviderException? Failure, string? Head, int Asked, List<string> Sent)> ReadAsync(
        string provider, string reference, CancellationToken cancellationToken)
    {
        int asked = 0;
        var sent = new List<string>();
        string name = JsonSerializer.Serialize(reference);
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(request =>
        {
            sent.Add(request.RequestUri!.AbsoluteUri);
            return Json(provider == "GitHub"
                ? $$$"""{"ref":{{{name}}},"object":{"sha":"{{{Head}}}"}}"""
                : $$$"""{"value":[{"name":{{{name}}},"objectId":"{{{Head}}}"}]}""");
        }), new FixedProviderCredentials(() =>
        {
            asked++;
            return Token;
        }));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) = Target(provider);
        try
        {
            string head = await services.Reader.ReadHeadAsync(connection, repository, reference, cancellationToken);
            return (null, head, asked, sent);
        }
        catch (WorkspaceProviderException failure)
        {
            return (failure, null, asked, sent);
        }
    }

    private static (WorkspaceProviderConnection Connection, ResolvedHostedRepository Repository) Target(string provider) =>
        provider == "GitHub" ? (s_gitHub, s_gitHubRepository) : (s_ado, s_adoRepository);

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };
}
