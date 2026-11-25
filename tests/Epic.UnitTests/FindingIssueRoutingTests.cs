using System.Security.Cryptography;
using System.Text;
using Epic.Modules.Reviews;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "finding-issue-publication")]
public sealed class FindingIssueRoutingTests
{
    private static readonly ProviderRepositoryDto s_repository = new("github", "https://github.com/acme", "42");
    private static readonly IssueDraftDto s_draft = new("Title", "Body");

    /// <summary>
    /// Sends both operations to the one provider that answers for the origin, and to no other.
    /// </summary>
    [Fact]
    public async Task Router_OriginOfOneProvider_SendsBothOperationsThere()
    {
        var gitHub = new Provider();
        var other = new Provider();
        var router = new RoutingRepositoryIssueService(
        [
            new IssueProviderRegistration(origin => origin.StartsWith("github:", StringComparison.Ordinal), gitHub),
            new IssueProviderRegistration(origin => origin.StartsWith("other:", StringComparison.Ordinal), other)
        ]);

        IssueTargetDto target = await router.GetTargetAsync("github:acme/repo", s_repository, TestContext.Current.CancellationToken);
        IssueReferenceDto issue = await router.CreateAsync("github:acme/repo", s_repository, target.Visibility, s_draft, TestContext.Current.CancellationToken);

        Assert.Equal(55, issue.Number);
        Assert.Equal(new[] { "target github:acme/repo", "create github:acme/repo Internal Title" }, gitHub.Calls);
        Assert.Empty(other.Calls);
    }

    /// <summary>
    /// Refuses an origin whose provider registered no issue service as unsupported. Nothing is called.
    /// </summary>
    [Fact]
    public void Router_OriginWithoutAnIssueProvider_IsUnsupported()
    {
        var gitHub = new Provider();
        var router = new RoutingRepositoryIssueService([new IssueProviderRegistration(origin => origin.StartsWith("github:", StringComparison.Ordinal), gitHub)]);

        PullRequestAccessException read = Assert.Throws<PullRequestAccessException>(() =>
            { _ = router.GetTargetAsync("ado:org/project", s_repository, TestContext.Current.CancellationToken); });
        PullRequestAccessException write = Assert.Throws<PullRequestAccessException>(() =>
            { _ = router.CreateAsync("ado:org/project", s_repository, RepositoryVisibility.Private, s_draft, TestContext.Current.CancellationToken); });

        Assert.Equal(PullRequestFailureKind.UnsupportedOperation, read.Kind);
        Assert.Equal(PullRequestFailureKind.UnsupportedOperation, write.Kind);
        Assert.False(write.WriteMayHaveCompleted);
        Assert.Empty(gitHub.Calls);
    }

    /// <summary>
    /// Refuses an origin that two providers claim, instead of picking one.
    /// </summary>
    [Fact]
    public void Router_OriginOfTwoProviders_IsRefused()
    {
        var first = new Provider();
        var second = new Provider();
        var router = new RoutingRepositoryIssueService([new IssueProviderRegistration(_ => true, first), new IssueProviderRegistration(_ => true, second)]);

        PullRequestAccessException error = Assert.Throws<PullRequestAccessException>(() =>
            { _ = router.CreateAsync("github:acme/repo", s_repository, RepositoryVisibility.Private, s_draft, TestContext.Current.CancellationToken); });

        Assert.Equal(PullRequestFailureKind.Validation, error.Kind);
        Assert.Empty(first.Calls);
        Assert.Empty(second.Calls);
    }

    /// <summary>
    /// Pins layout version 1 of the issue fingerprint byte for byte, with the layout written out here
    /// independently of the application code.
    /// </summary>
    [Fact]
    public void Fingerprint_IssueLayoutVersionOne_IsTheHashOfTheWrittenLayout()
    {
        var command = new OpenFindingIssue(new Guid("11111111-1111-1111-1111-111111111111"), "finding", "revision",
            new Guid("22222222-2222-2222-2222-222222222222"), "Title", "Body", RepositoryVisibility.Internal);
        const string Layout = """{"version":1,"workspaceId":"11111111-1111-1111-1111-111111111111","findingId":"finding","revisionId":"revision","operationKey":"22222222-2222-2222-2222-222222222222","title":"Title","body":"Body","confirmedVisibility":"Internal","repository":{"provider":"github","organization":"https://github.com/acme","nativeRepositoryId":"42"}}""";

        byte[] fingerprint = RegistrationFingerprint.ForIssue(command, s_repository);

        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(Layout)), fingerprint);
    }

    /// <summary>
    /// Changes the fingerprint when the title, the text, the confirmed visibility or the repository changes,
    /// so one operation key cannot stand for another issue.
    /// </summary>
    [Fact]
    public void Fingerprint_AnyPartOfTheIntent_ChangesIt()
    {
        var command = new OpenFindingIssue(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private);
        byte[] original = RegistrationFingerprint.ForIssue(command, s_repository);

        Assert.NotEqual(original, RegistrationFingerprint.ForIssue(command with { Title = "Other" }, s_repository));
        Assert.NotEqual(original, RegistrationFingerprint.ForIssue(command with { Body = "Other" }, s_repository));
        Assert.NotEqual(original, RegistrationFingerprint.ForIssue(command with { ConfirmedVisibility = RepositoryVisibility.Public }, s_repository));
        Assert.NotEqual(original, RegistrationFingerprint.ForIssue(command, s_repository with { NativeRepositoryId = "43" }));
        Assert.Equal(original, RegistrationFingerprint.ForIssue(command with { }, s_repository));
    }

    private sealed class Provider : IRepositoryIssueService
    {
        internal List<string> Calls { get; } = [];

        public Task<IssueTargetDto> GetTargetAsync(string origin, ProviderRepositoryDto repository, CancellationToken cancellationToken)
        {
            Calls.Add("target " + origin);
            return Task.FromResult(new IssueTargetDto(repository, RepositoryVisibility.Internal, true, new Uri("https://github.com/acme/repo")));
        }

        public Task<IssueReferenceDto> CreateAsync(string origin, ProviderRepositoryDto repository, RepositoryVisibility confirmedVisibility,
            IssueDraftDto draft, CancellationToken cancellationToken)
        {
            Calls.Add($"create {origin} {confirmedVisibility} {draft.Title}");
            return Task.FromResult(new IssueReferenceDto(repository, 55, "6430608264", new Uri("https://github.com/acme/repo/issues/55")));
        }
    }
}
