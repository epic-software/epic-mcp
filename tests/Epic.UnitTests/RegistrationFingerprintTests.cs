using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Findings;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins the frozen fingerprint layouts. A retained operation key carries a fingerprint that an earlier build
/// computed, so these vectors must never change without a migration of the retained rows.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "operation-fingerprints")]
public sealed class RegistrationFingerprintTests
{
    private static Func<PostFindingComment, PullRequestLocatorDto, byte[]> Sut => RegistrationFingerprint.ForComment;

    private static readonly Guid Repository = new("10000000-0000-0000-0000-0000000000aa");
    private static readonly Guid Workspace = new("10000000-0000-0000-0000-0000000000bb");
    private static readonly PullRequestLocatorDto Target = new(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");

    [Test]
    [Arguments(true, "FC7903AF79B0B34BD610A36CD53BE7AA4CBF20D974E419F4FEE235859F2B31C0")]
    [Arguments(false, "F77876E211062678176CAE76C770A13D88C66EE07C799497DBABEC7C5C618C2C")]
    public async Task ForFinding_KnownRegistration_MatchesTheVectorOfEarlierBuilds(bool withPullRequest, string expected)
    {
        // Arrange
        RegisterFindingRequest request = withPullRequest ? Registration() : Registration() with { PullRequest = null };

        byte[] fingerprint = RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(request));

        // Act
        var actual = Convert.ToHexString(fingerprint);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    [Test]
    [Arguments(true, "153C4CF1EFCD6E6FAA8F530EE427C11E5AEA9BE816B3443CC887FC5176FC7052")]
    [Arguments(false, "DF5A8D8C1E2526DC5F13A5975543B236F6FEB80C88632D7B989731B2C32BC599")]
    public async Task ForComment_KnownPublication_MatchesTheVectorOfEarlierBuilds(bool withPlacement, string expected)
    {
        // Arrange
        PostFindingComment command = Comment(withPlacement ? new CommentAnchorDto("/src/File.cs", 10, 11, "commit-1") : null);

        byte[] fingerprint = Sut(command, Target);

        // Act
        var actual = Convert.ToHexString(fingerprint);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ForComment_AnyPublication_EqualsTheSerializerLayoutItReplaced(bool withPlacement)
    {
        // Arrange
        PostFindingComment command = Comment(withPlacement ? new CommentAnchorDto("src/File.cs", 3, 5, "head") : null);
        byte[] reflected = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Command = command, Target }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        // Act
        var actual = Sut(command, Target);

        // Assert
        await Assert.That(actual).IsEquivalentTo(reflected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ForFinding_ChangedEvidenceOwnerScopeOrPullRequest_ChangesTheFingerprint()
    {
        // Arrange
        RegisterFindingRequest request = Registration();
        string original = Fingerprint(request);

        // Act
        var actual = Fingerprint(request with { Title = "Another title" });

        // Assert
        await Assert.That(actual).IsNotEqualTo(original);
        await Assert.That(Fingerprint(request with { OwnerReference = "another-owner" })).IsNotEqualTo(original);
        await Assert.That(Fingerprint(request with { RepositoryKey = "another-repo" })).IsNotEqualTo(original);
        await Assert.That(Fingerprint(request with { RepositoryId = Guid.NewGuid() })).IsNotEqualTo(original);
        await Assert.That(Fingerprint(request with { RevisionId = "golden-r2" })).IsNotEqualTo(original);
        await Assert.That(Fingerprint(request with { PullRequest = request.PullRequest! with { Number = 43 } })).IsNotEqualTo(original);
        await Assert.That(Fingerprint(request with { OperationKey = "another-operation" })).IsEqualTo(original);
        await Assert.That(Fingerprint(request with { PullRequest = request.PullRequest! with { Title = "Renamed pull request" } })).IsEqualTo(original);
    }

    [Test]
    public async Task ForComment_ChangedTextPlacementScopeOrTarget_ChangesTheFingerprint()
    {
        // Arrange
        PostFindingComment command = Comment(new CommentAnchorDto("src/File.cs", 3, 5, "head"));
        string original = Convert.ToHexString(Sut(command, Target));

        // Act
        var actual = Convert.ToHexString(Sut(command with { Body = "Other text" }, Target));

        // Assert
        await Assert.That(actual).IsNotEqualTo(original);
        await Assert.That(Convert.ToHexString(Sut(command with { Placement = null }, Target))).IsNotEqualTo(original);
        await Assert.That(Convert.ToHexString(Sut(command with { Placement = new CommentAnchorDto("src/File.cs", 3, 6, "head") }, Target))).IsNotEqualTo(original);
        await Assert.That(Convert.ToHexString(Sut(command with { RevisionId = "golden-r2" }, Target))).IsNotEqualTo(original);
        await Assert.That(Convert.ToHexString(Sut(command, Target with { Reference = "number:43" }))).IsNotEqualTo(original);
    }

    private static string Fingerprint(RegisterFindingRequest request) =>
        Convert.ToHexString(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(request)));

    private static PostFindingComment Comment(CommentAnchorDto? placement) => new(Workspace, "finding-golden", "golden-r1",
        new Guid("20000000-0000-0000-0000-0000000000cc"), "Body \"quoted\" é <tag>\r\nnext", placement);

    private static RegisterFindingRequest Registration() => new("golden-operation", "Golden title", "Golden description", "golden-owner",
        "golden-repo", "golden-r1", 1, "High", Convert.ToBase64String(Encoding.UTF8.GetBytes("# Report\r\nLine\r\n")), Repository,
        new EvidencePayload(
            new("Reporter name", "RN", "subject-1"),
            [new(new("source-repo", "commit-1", "src/File.cs", "10-12"), "line one\r\nline two", "E1"), new(new("source-repo", "commit-1", "src/Other.cs"), "other")],
            "Assessment text",
            [new("Step one", "E1"), new("Step two")],
            new("Plan text", [new("Reproduced", "Runner", "Output é"), new("NotRun")],
                [new("obs-1", "golden-repo", "golden-r1", "source-repo", "commit-1", "Verified", new("source-repo", "commit-1", "src/File.cs", "10-12"),
                    new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(1)), null, "Verifier", null, "Scope text")]),
            [new("https://example.test/doc", "Doc description", [new("Passage text", "Capturer")]), new("ref-2")]),
        "{\"k\":1}",
        new PullRequestPayload(new("github", "acme", "native-1"), 42, null, new("github", "fork-owner", "native-2"), "refs/heads/topic", "refs/heads/main",
            "PR title", "open", false, "author", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), null, new Uri("https://example.test/pr/42"),
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)));
}
