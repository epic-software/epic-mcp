using System.Net;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Verifies which files a caller may ask for, and that a refused one reaches neither the credential source nor a
/// provider, also when the other files of the read are valid.
/// </summary>
public sealed class HostedFileRequestTests
{
    private const string Commit = "abcdefabcdefabcdefabcdefabcdefabcdefabcd";
    private const string PathFragment = "Use a forward-slash path inside the repository";
    private const string SizeFragment = "from 1 byte to 64 MiB";

    private static readonly Guid s_workspace = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly WorkspaceProviderConnection s_gitHub =
        new(Guid.Parse("30000000-0000-0000-0000-000000000003"), s_workspace, "GitHub", new("https://github.com"));
    private static readonly WorkspaceProviderConnection s_ado =
        new(Guid.Parse("40000000-0000-0000-0000-000000000004"), s_workspace, "AzureDevOps", new("https://dev.azure.com/approved"));
    private static readonly ResolvedHostedRepository s_gitHubRepository =
        new(new("github", "https://github.com/owner", "42"), "Owner/ledger", "ledger", new("https://github.com/Owner/ledger.git"));
    private static readonly ResolvedHostedRepository s_adoRepository =
        new(new("ado", "https://dev.azure.com/approved", "10000000-0000-0000-0000-000000000001"), "Finance/Ledger", "Ledger",
            new("https://dev.azure.com/approved/Finance/_git/Ledger"));

    /// <summary>
    /// Refuses a path that names no file inside the repository.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task ReadFiles_WithAPathThatIsNotAdmitted_IsRefusedBeforeAnythingIsUsed([Matrix("GitHub", "AzureDevOps")] string provider,
        [Matrix(null, "/README.md", "docs/", "docs//README.md", ".", "docs/./README.md", "..", "docs/../../README.md", "docs\\README.md",
            "a\0b", "a\nb", "a\u007fb")] string? path, CancellationToken cancellationToken)
    {
        // Arrange
        using var arranged = new Arrangement(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            arranged.ReadAsync([new("README.md", 64), new(path!, 64)], cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).Contains(PathFragment, StringComparison.Ordinal);
        await arranged.AssertNothingUsedAsync();
    }

    /// <summary>
    /// Refuses an empty path with a message of its own, because the path that names the root folder of a tree names no
    /// file.
    /// </summary>
    [Test]
    [Arguments("GitHub")]
    [Arguments("AzureDevOps")]
    public async Task ReadFiles_WithAnEmptyPath_AsksForThePathOfAFile_BeforeAnythingIsUsed(string provider, CancellationToken cancellationToken)
    {
        // Arrange
        using var arranged = new Arrangement(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            arranged.ReadAsync([new("README.md", 64), new("", 64)], cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).IsEqualTo("Name the file to read by its path inside the repository.");
        await arranged.AssertNothingUsedAsync();
    }

    /// <summary>
    /// Refuses a path one character above the longest, and an entry that is null.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task ReadFiles_WithATooLongPathOrNoRequest_IsRefusedBeforeAnythingIsUsed([Matrix("GitHub", "AzureDevOps")] string provider,
        [Matrix(true, false)] bool tooLong, CancellationToken cancellationToken)
    {
        // Arrange
        using var arranged = new Arrangement(provider);
        HostedFileRequest refused = tooLong ? new(new string('a', 4097), 64) : null!;

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            arranged.ReadAsync([new("README.md", 64), refused], cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).Contains(PathFragment, StringComparison.Ordinal);
        await arranged.AssertNothingUsedAsync();
    }

    /// <summary>
    /// Refuses a size limit outside 1 byte to 64 MiB.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task ReadFiles_WithASizeLimitOutsideTheRange_IsRefusedBeforeAnythingIsUsed([Matrix("GitHub", "AzureDevOps")] string provider,
        [Matrix(0, -1, int.MinValue, 67_108_865)] int sizeLimit, CancellationToken cancellationToken)
    {
        // Arrange
        using var arranged = new Arrangement(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            arranged.ReadAsync([new("README.md", 64), new("LICENSE", sizeLimit)], cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await Assert.That(failure.Message).Contains(SizeFragment, StringComparison.Ordinal);
        await arranged.AssertNothingUsedAsync();
    }

    /// <summary>
    /// Sends the read of a file at each bound that is still admitted. The endpoint hides it, so the read ends there.
    /// </summary>
    [Test]
    [Arguments("GitHub", 4096, 64)]
    [Arguments("GitHub", 9, 1)]
    [Arguments("GitHub", 9, 67_108_864)]
    [Arguments("AzureDevOps", 4096, 64)]
    [Arguments("AzureDevOps", 9, 1)]
    [Arguments("AzureDevOps", 9, 67_108_864)]
    public async Task ReadFiles_AtABoundOfARequest_AsksTheProvider(string provider, int pathLength, int sizeLimit, CancellationToken cancellationToken)
    {
        // Arrange
        using var arranged = new Arrangement(provider);

        // Act
        WorkspaceProviderException? failure = await Assert.That(() =>
            arranged.ReadAsync([new(new string('a', pathLength), sizeLimit)], cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.NotFound);
        await Assert.That(arranged.Sent).IsEqualTo(1);
    }

    /// <summary>
    /// Refuses a missing connection, repository or list of files as a mistake of the caller.
    /// </summary>
    [Test]
    [Arguments("connection")]
    [Arguments("repository")]
    [Arguments("files")]
    public async Task ReadFiles_WithoutAnArgument_IsAnArgumentFailure(string missing, CancellationToken cancellationToken)
    {
        // Arrange
        using var arranged = new Arrangement("GitHub");

        // Act
        ArgumentNullException? failure = await Assert.That(() => arranged.Reader.ReadFilesAsync(
            missing == "connection" ? null! : s_gitHub,
            missing == "repository" ? null! : s_gitHubRepository, Commit,
            missing == "files" ? null! : [new("README.md", 64)], cancellationToken)).ThrowsExactly<ArgumentNullException>();

        // Assert
        await Assert.That(failure!.ParamName).IsEqualTo(missing);
        await arranged.AssertNothingUsedAsync();
    }

    /// <summary>
    /// Names the mistake of the caller before the state of the repository, when a disabled one is asked for a file that
    /// is not admitted.
    /// </summary>
    [Test]
    public async Task ReadFiles_OfADisabledRepositoryWithAPathThatIsNotAdmitted_IsAnInvalidRequest(CancellationToken cancellationToken)
    {
        // Arrange
        using var arranged = new Arrangement("GitHub");

        // Act
        WorkspaceProviderException? failure = await Assert.That(() => arranged.Reader.ReadFilesAsync(s_gitHub,
            s_gitHubRepository with { IsDisabled = true }, Commit, [new("..", 64)], cancellationToken)).ThrowsExactly<WorkspaceProviderException>();

        // Assert
        await Assert.That(failure!.Failure).IsEqualTo(WorkspaceProviderFailure.InvalidRequest);
        await arranged.AssertNothingUsedAsync();
    }

    /// <summary>
    /// Counts what is asked of the credential source and sent to a provider that hides everything.
    /// </summary>
    private sealed class Arrangement : IDisposable
    {
        private readonly RecordingCredentialSource _credentials;
        private readonly HostedTestServices _services;
        private readonly bool _gitHub;

        internal Arrangement(string provider)
        {
            _gitHub = provider == "GitHub";
            _credentials = new(ProviderCredential.PersonalToken(provider, ProviderGrant.Workspace, "file-fixture"));
            _services = new(new DesignerProviderTests.CallbackHandler(_ =>
            {
                Sent++;
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}") };
            }), _credentials);
        }

        internal int Sent { get; private set; }

        internal IWorkspaceHostedRepositories Reader => _services.Reader;

        internal Task<HostedFile[]> ReadAsync(HostedFileRequest[] files, CancellationToken cancellationToken) =>
            Reader.ReadFilesAsync(_gitHub ? s_gitHub : s_ado, _gitHub ? s_gitHubRepository : s_adoRepository, Commit, files, cancellationToken);

        internal async Task AssertNothingUsedAsync()
        {
            await Assert.That(_credentials.Requests).IsEmpty();
            await Assert.That(Sent).IsEqualTo(0);
        }

        public void Dispose() => _services.Dispose();
    }
}
