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
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Pins the frozen fingerprint layouts. A retained operation key carries a fingerprint that an earlier build
/// computed, so these vectors must never change without a migration of the retained rows.
/// </summary>
[Trait("Boundary", "Unit")]
[Trait("Requirement", "operation-fingerprints")]
public sealed class RegistrationFingerprintTests
{
    private static readonly Guid Repository = new("10000000-0000-0000-0000-0000000000aa");
    private static readonly Guid Workspace = new("10000000-0000-0000-0000-0000000000bb");
    private static readonly PullRequestLocatorDto Target = new(new ProviderRepositoryDto("github", "acme", "native-1"), "number:42");

    [Theory]
    [InlineData(true, "FC7903AF79B0B34BD610A36CD53BE7AA4CBF20D974E419F4FEE235859F2B31C0")]
    [InlineData(false, "F77876E211062678176CAE76C770A13D88C66EE07C799497DBABEC7C5C618C2C")]
    public void ForFinding_KnownRegistration_MatchesTheVectorOfEarlierBuilds(bool withPullRequest, string expected)
    {
        RegisterFindingRequest request = withPullRequest ? Registration() : Registration() with { PullRequest = null };

        byte[] fingerprint = RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(request));

        Assert.Equal(expected, Convert.ToHexString(fingerprint));
    }

    [Theory]
    [InlineData(true, "153C4CF1EFCD6E6FAA8F530EE427C11E5AEA9BE816B3443CC887FC5176FC7052")]
    [InlineData(false, "DF5A8D8C1E2526DC5F13A5975543B236F6FEB80C88632D7B989731B2C32BC599")]
    public void ForComment_KnownPublication_MatchesTheVectorOfEarlierBuilds(bool withPlacement, string expected)
    {
        PostFindingComment command = Comment(withPlacement ? new CommentAnchorDto("/src/File.cs", 10, 11, "commit-1") : null);

        byte[] fingerprint = RegistrationFingerprint.ForComment(command, Target);

        Assert.Equal(expected, Convert.ToHexString(fingerprint));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ForComment_AnyPublication_EqualsTheSerializerLayoutItReplaced(bool withPlacement)
    {
        PostFindingComment command = Comment(withPlacement ? new CommentAnchorDto("src/File.cs", 3, 5, "head") : null);
        byte[] reflected = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Command = command, Target }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        Assert.Equal(reflected, RegistrationFingerprint.ForComment(command, Target));
    }

    [Fact]
    public void ForFinding_ChangedEvidenceOwnerScopeOrPullRequest_ChangesTheFingerprint()
    {
        RegisterFindingRequest request = Registration();
        string original = Fingerprint(request);

        Assert.NotEqual(original, Fingerprint(request with { Title = "Another title" }));
        Assert.NotEqual(original, Fingerprint(request with { OwnerReference = "another-owner" }));
        Assert.NotEqual(original, Fingerprint(request with { RepositoryKey = "another-repo" }));
        Assert.NotEqual(original, Fingerprint(request with { RepositoryId = Guid.NewGuid() }));
        Assert.NotEqual(original, Fingerprint(request with { RevisionId = "golden-r2" }));
        Assert.NotEqual(original, Fingerprint(request with { PullRequest = request.PullRequest! with { Number = 43 } }));
        Assert.Equal(original, Fingerprint(request with { OperationKey = "another-operation" }));
        Assert.Equal(original, Fingerprint(request with { PullRequest = request.PullRequest! with { Title = "Renamed pull request" } }));
    }

    [Fact]
    public void ForComment_ChangedTextPlacementScopeOrTarget_ChangesTheFingerprint()
    {
        PostFindingComment command = Comment(new CommentAnchorDto("src/File.cs", 3, 5, "head"));
        string original = Convert.ToHexString(RegistrationFingerprint.ForComment(command, Target));

        Assert.NotEqual(original, Convert.ToHexString(RegistrationFingerprint.ForComment(command with { Body = "Other text" }, Target)));
        Assert.NotEqual(original, Convert.ToHexString(RegistrationFingerprint.ForComment(command with { Placement = null }, Target)));
        Assert.NotEqual(original, Convert.ToHexString(RegistrationFingerprint.ForComment(command with { Placement = new CommentAnchorDto("src/File.cs", 3, 6, "head") }, Target)));
        Assert.NotEqual(original, Convert.ToHexString(RegistrationFingerprint.ForComment(command with { RevisionId = "golden-r2" }, Target)));
        Assert.NotEqual(original, Convert.ToHexString(RegistrationFingerprint.ForComment(command, Target with { Reference = "number:43" })));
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
