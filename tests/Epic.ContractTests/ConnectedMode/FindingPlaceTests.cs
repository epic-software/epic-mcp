using System.Security.Cryptography;
using System.Text;
using Epic.Modules.Reviews.Live;
using Epic.Reviews.Live;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Reads the place of a finding from real Git repositories. The expected hashes are fixed values, so that the reader of a
/// published finding can compare its own implementation with the same bytes.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class FindingPlaceTests : IDisposable
{
    // The SHA-256 of "one", "two" with a line feed after each, and with a carriage return and a line feed after each.
    private const string LineFeeds = "c3f9c8c283a2b1f2f1896f27a01cbe3cddc0c9d93f752e4639035a0f5b36f6e8";
    private const string CarriageReturns = "6f4792b265fe72790b344fd3ef5294701d9d087bed9fce815c0f4bbad6d2ed87";

    private static readonly Guid s_workspace = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid s_repository = new("20000000-0000-0000-0000-000000000002");
    private readonly GitCheckoutFixture _git = new();

    private ReviewCheckout Sut => On(_git.Path);

    /// <summary>
    /// The hash covers the bytes of the blob and no line ending is changed, in a file that the commit holds with line
    /// feeds and in one that it holds with carriage returns.
    /// </summary>
    /// <param name="content">The content that is committed as it is.</param>
    /// <param name="hash">The SHA-256 of its bytes.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-finding-place")]
    [Arguments("one\ntwo\n", LineFeeds)]
    [Arguments("one\r\ntwo\r\n", CarriageReturns)]
    public async Task Place_OfACommittedLine_HoldsTheHashOfTheBlob(string content, string hash, CancellationToken cancellationToken)
    {
        // Arrange
        string head = await CommitAsync("src/Rules.cs", content, cancellationToken);

        // Act
        FindingPlace? place = await Sut.PlaceAsync(s_workspace, s_repository, head, "src/Rules.cs", 2, cancellationToken);

        // Assert
        await Assert.That(place).IsEqualTo(new FindingPlace(head, "src/Rules.cs", 2, 2, hash));
    }

    /// <summary>
    /// With <c>core.autocrlf</c> the file in the folder has carriage returns while the commit holds line feeds. Only the
    /// hash of the commit finds the file again elsewhere.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-finding-place")]
    public async Task Place_WithConvertedLineEndings_HoldsTheHashOfTheCommitAndNotOfTheFolder(CancellationToken cancellationToken)
    {
        // Arrange
        string head = await CommitAsync("Rules.cs", "one\ntwo\n", cancellationToken);
        string file = Path.Combine(_git.Path, "Rules.cs");
        await _git.GitAsync(["config", "core.autocrlf", "true"], cancellationToken);
        File.Delete(file);
        await _git.GitAsync(["checkout", "--", "Rules.cs"], cancellationToken);

        // Act
        FindingPlace? place = await Sut.PlaceAsync(s_workspace, s_repository, head, "Rules.cs", 1, cancellationToken);

        // Assert
        await Assert.That(Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(file, cancellationToken)))).IsEqualTo(CarriageReturns);
        await Assert.That(await _git.GitAsync(["status", "--porcelain"], cancellationToken)).IsEmpty();
        await Assert.That(place!.FileHash).IsEqualTo(LineFeeds);
    }

    /// <summary>
    /// Later work in the folder, committed or not, leaves the place at the commit that was checked.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-finding-place")]
    public async Task Place_AfterLaterWork_IsOfTheCheckedCommit(CancellationToken cancellationToken)
    {
        // Arrange
        string head = await CommitAsync("Rules.cs", "one\ntwo\n", cancellationToken);
        await CommitAsync("Rules.cs", "three\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_git.Path, "Rules.cs"), "not committed\n", cancellationToken);

        // Act
        FindingPlace? place = await Sut.PlaceAsync(s_workspace, s_repository, head, "Rules.cs", 2, cancellationToken);

        // Assert
        await Assert.That(place).IsEqualTo(new FindingPlace(head, "Rules.cs", 2, 2, LineFeeds));
    }

    /// <summary>
    /// A byte order mark is part of the bytes, and a file without a line end after its last line still has that line.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-finding-place")]
    public async Task Place_OfAFileWithAByteOrderMark_HashesTheMarkToo(CancellationToken cancellationToken)
    {
        // Arrange
        string head = await CommitAsync("Rules.cs", "\uFEFFone\ntwo", cancellationToken);
        string expected = Convert.ToHexStringLower(SHA256.HashData([0xEF, 0xBB, 0xBF, .. Encoding.ASCII.GetBytes("one\ntwo")]));

        // Act
        FindingPlace? place = await Sut.PlaceAsync(s_workspace, s_repository, head, "Rules.cs", 2, cancellationToken);

        // Assert
        await Assert.That(place!.FileHash).IsEqualTo(expected);
    }

    /// <summary>
    /// Lines are counted as an editor counts them, so a carriage return alone ends a line as well.
    /// </summary>
    /// <param name="content">The committed content.</param>
    /// <param name="lines">How many lines an editor shows with text in them.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-finding-place")]
    [Arguments("one\rtwo\rthree", 3)]
    [Arguments("one\r\ntwo\r\n", 2)]
    [Arguments("one\n\ntwo\r", 3)]
    public async Task Place_BehindTheLastLine_IsNotKnown(string content, int lines, CancellationToken cancellationToken)
    {
        // Arrange
        string head = await CommitAsync("Rules.cs", content, cancellationToken);

        // Act
        FindingPlace? last = await Sut.PlaceAsync(s_workspace, s_repository, head, "Rules.cs", lines, cancellationToken);
        FindingPlace? behind = await Sut.PlaceAsync(s_workspace, s_repository, head, "Rules.cs", lines + 1, cancellationToken);

        // Assert
        await Assert.That(last!.LastLine).IsEqualTo(lines);
        await Assert.That(behind).IsNull();
    }

    /// <summary>
    /// In a linked worktree the path is relative to the root of that worktree, and the commit is the one checked there.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-finding-place")]
    public async Task Place_InAWorktree_IsRelativeToTheRootOfTheWorktree(CancellationToken cancellationToken)
    {
        // Arrange
        string main = await CommitAsync("src/Rules.cs", "one\n", cancellationToken);
        string worktree = Path.Combine(Path.GetDirectoryName(_git.Path)!, "worktree");
        await _git.GitAsync(["worktree", "add", "--quiet", "-b", "fix", worktree], cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(worktree, "src", "Rules.cs"), "one\ntwo\n", cancellationToken);
        await _git.GitAsync(["-C", worktree, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.com", "-c", "commit.gpgsign=false",
            "-c", "core.autocrlf=false", "commit", "--quiet", "--all", "--message", "Fix"], cancellationToken);
        string head = await _git.GitAsync(["-C", worktree, "rev-parse", "HEAD"], cancellationToken);

        // Act
        FindingPlace? place = await On(worktree).PlaceAsync(s_workspace, s_repository, head, "src/Rules.cs", 2, cancellationToken);

        // Assert
        await Assert.That(head).IsNotEqualTo(main);
        await Assert.That(place).IsEqualTo(new FindingPlace(head, "src/Rules.cs", 2, 2, LineFeeds));
    }

    /// <summary>
    /// A location that the commit does not hold as a line of a file gives no place and no failure: free text, a path
    /// outside the repository, another spelling, a folder, a line that is not there and a file that is not committed.
    /// </summary>
    /// <param name="file">The file as the location names it.</param>
    /// <param name="line">The line as the location names it.</param>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-finding-place")]
    [Arguments("the handler that cancels an order twice", 1)]
    [Arguments("Batch path: see the second loop", 1)]
    [Arguments("", 1)]
    [Arguments("../Rules.cs", 1)]
    [Arguments("src\\Rules.cs", 1)]
    [Arguments("src/rules.cs", 1)]
    [Arguments("src", 1)]
    [Arguments("src/Rules.cs", 0)]
    [Arguments("src/Rules.cs", 3)]
    [Arguments("src/Draft.cs", 1)]
    public async Task Place_OfALocationThatTheCommitDoesNotHold_IsNotKnown(string file, int line, CancellationToken cancellationToken)
    {
        // Arrange
        string head = await CommitAsync("src/Rules.cs", "one\ntwo\n", cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(_git.Path, "src", "Draft.cs"), "one\n", cancellationToken);

        // Act
        FindingPlace? place = await Sut.PlaceAsync(s_workspace, s_repository, head, file, line, cancellationToken);

        // Assert
        await Assert.That(place).IsNull();
    }

    /// <summary>
    /// Without a checkout that holds the commit there is no place: a repository that is not mapped, a folder that is gone,
    /// a folder below the root of the repository, and a commit that is abbreviated or not in the clone.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-finding-place")]
    public async Task Place_WithoutTheCommitOnThisPc_IsNotKnown(CancellationToken cancellationToken)
    {
        // Arrange
        string head = await CommitAsync("src/Rules.cs", "one\ntwo\n", cancellationToken);
        Task<FindingPlace?> PlaceAsync(ReviewCheckout checkout, string commit, string file = "src/Rules.cs") =>
            checkout.PlaceAsync(s_workspace, s_repository, commit, file, 1, cancellationToken);

        // Act
        FindingPlace?[] places =
        [
            await PlaceAsync(On(null), head),
            await PlaceAsync(On(Path.Combine(_git.Path, "gone")), head),
            await PlaceAsync(On(Path.Combine(_git.Path, "src")), head, "Rules.cs"),
            await PlaceAsync(Sut, head[..12]),
            await PlaceAsync(Sut, new string('a', 40))
        ];

        // Assert
        await Assert.That(places).IsEquivalentTo(new FindingPlace?[5], CollectionOrdering.Matching);
    }

    /// <inheritdoc />
    public void Dispose() => _git.Dispose();

    private async Task<string> CommitAsync(string file, string content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_git.Path, file))!);
        await _git.CommitAsync(file, content, cancellationToken);
        return await _git.GitAsync(["rev-parse", "HEAD"], cancellationToken);
    }

    private static ReviewCheckout On(string? folder) => new(new Mapped(folder));

    private sealed class Mapped(string? folder) : IWorkspaceRepositoryAssignments
    {
        /// <inheritdoc />
        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
            CancellationToken cancellationToken = default) =>
            [new(s_workspace, "Workspace", s_repository, "Orders", null, folder)];
    }
}
