using System.Net;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a hosted read by an Azure DevOps repository ID takes the ID only as a find returns it. The GitHub reads
/// are held to the form of GitHub in <see cref="HostedRunReadTests"/>.
/// </summary>
public sealed class HostedRepositoryIdTests
{
    private const string Id = "10000000-0000-0000-0000-00000000000a";
    private const string Commit = "1111111111111111111111111111111111111111";

    private static readonly WorkspaceProviderConnection s_ado = new(Guid.Parse("40000000-0000-0000-0000-000000000004"),
        Guid.Parse("20000000-0000-0000-0000-000000000002"), "AzureDevOps", new("https://dev.azure.com/approved"));

    /// <summary>
    /// Refuses an ID in upper case, with white space around it or in any other form before a credential is asked for and
    /// before anything is sent, so no credential is asked for one text while the repository of another is read.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task AzureDevOps_ReadByAnIdThatIsNotCanonical_IsRefusedBeforeAnythingIsUsed(
        [Matrix("10000000-0000-0000-0000-00000000000A", " " + Id, Id + " ", Id + "\n", "{" + Id + "}", "1000000000000000000000000000000a",
            "00000000-0000-0000-0000-000000000000", "42", "")] string id,
        [Matrix("find", "branches", "commit")] string read, CancellationToken cancellationToken)
    {
        // Arrange
        int sent = 0;
        var credentials = new RecordingCredentialSource(ProviderCredential.PersonalToken("AzureDevOps", ProviderGrant.Workspace, "id-fixture"));
        using var services = new HostedTestServices(new DesignerProviderTests.CallbackHandler(_ =>
        {
            sent++;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }), credentials);
        var repository = new ResolvedHostedRepository(new("ado", "https://dev.azure.com/approved", id), "Finance/Ledger", "Ledger",
            new("https://dev.azure.com/approved/Finance/_git/Ledger"));
        await Assert.That(GitObjectId.TryParse(Commit, out GitObjectId? commit)).IsTrue();

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => read switch
        {
            "find" => (Task)services.Reader.ResolveByIdAsync(s_ado, id, cancellationToken),
            "branches" => services.Reader.ListBranchesAsync(s_ado, repository, cancellationToken),
            "commit" => services.Reader.VerifyCommitAsync(s_ado, id, commit!, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(read))
        }).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(failure.Message).IsEqualTo("The retained Azure DevOps repository identity is invalid.");
        await Assert.That(credentials.Requests).IsEmpty();
        await Assert.That(sent).IsEqualTo(0);
    }
}
