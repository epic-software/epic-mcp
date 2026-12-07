using System.Security.Cryptography;
using System.Text;
using Epic.Modules.Reviews;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

[Property("Requirement", "finding-issue-publication")]
public sealed class FindingIssueRoutingTests
{
    private readonly List<IssueProviderRegistration> _providers = [];
    private RoutingRepositoryIssueService Sut => new(_providers);

    private static readonly ProviderRepositoryDto s_repository = new("github", "https://github.com/acme", "42");
    private static readonly IssueDraftDto s_draft = new("Title", "Body");

    /// <summary>
    /// Sends both operations to the one provider that answers for the origin, and to no other.
    /// </summary>
    [Test]
    public async Task Router_OriginOfOneProvider_SendsBothOperationsThere(CancellationToken cancellationToken)
    {
        // Arrange
        var gitHub = new Provider();
        var other = new Provider();
        _providers.AddRange([new IssueProviderRegistration(origin => origin.StartsWith("github:", StringComparison.Ordinal), gitHub),
            new IssueProviderRegistration(origin => origin.StartsWith("other:", StringComparison.Ordinal), other)]);

        IssueTargetDto target = await Sut.GetTargetAsync("github:acme/repo", s_repository, cancellationToken);

        // Act
        IssueReferenceDto issue = await Sut.CreateAsync("github:acme/repo", s_repository, target.Visibility, s_draft, cancellationToken);

        // Assert
        await Assert.That(issue.Number).IsEqualTo(55);
        await Assert.That(gitHub.Calls).IsEquivalentTo(new[] { "target github:acme/repo", "create github:acme/repo Internal Title" }, CollectionOrdering.Matching);
        await Assert.That(other.Calls).IsEmpty();
    }

    /// <summary>
    /// Refuses an origin whose provider registered no issue service as unsupported. Nothing is called.
    /// </summary>
    [Test]
    public async Task Router_OriginWithoutAnIssueProvider_IsUnsupported(CancellationToken cancellationToken)
    {
        // Arrange
        var gitHub = new Provider();
        _providers.AddRange([new IssueProviderRegistration(origin => origin.StartsWith("github:", StringComparison.Ordinal), gitHub)]);

        // Act
        Action act = () =>
            { _ = Sut.GetTargetAsync("ado:org/project", s_repository, cancellationToken); };

        // Assert
        PullRequestAccessException read = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        PullRequestAccessException write = (await Assert.That(() =>
            { _ = Sut.CreateAsync("ado:org/project", s_repository, RepositoryVisibility.Private, s_draft, cancellationToken); }).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(read.Kind).IsEqualTo(PullRequestFailureKind.UnsupportedOperation);
        await Assert.That(write.Kind).IsEqualTo(PullRequestFailureKind.UnsupportedOperation);
        await Assert.That(write.WriteMayHaveCompleted).IsFalse();
        await Assert.That(gitHub.Calls).IsEmpty();
    }

    /// <summary>
    /// Refuses an origin that two providers claim, instead of picking one.
    /// </summary>
    [Test]
    public async Task Router_OriginOfTwoProviders_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        var first = new Provider();
        var second = new Provider();
        _providers.AddRange([new IssueProviderRegistration(_ => true, first), new IssueProviderRegistration(_ => true, second)]);

        // Act
        Action act = () =>
            { _ = Sut.CreateAsync("github:acme/repo", s_repository, RepositoryVisibility.Private, s_draft, cancellationToken); };

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await Assert.That(first.Calls).IsEmpty();
        await Assert.That(second.Calls).IsEmpty();
    }

    /// <summary>
    /// Pins layout version 1 of the issue fingerprint byte for byte, with the layout written out here
    /// independently of the application code.
    /// </summary>
    [Test]
    public async Task Fingerprint_IssueLayoutVersionOne_IsTheHashOfTheWrittenLayout()
    {
        // Arrange
        var command = new OpenFindingIssue(new Guid("11111111-1111-1111-1111-111111111111"), "finding", "revision",
            new Guid("22222222-2222-2222-2222-222222222222"), "Title", "Body", RepositoryVisibility.Internal, s_repository.NativeRepositoryId);
        const string Layout = """{"version":1,"workspaceId":"11111111-1111-1111-1111-111111111111","findingId":"finding","revisionId":"revision","operationKey":"22222222-2222-2222-2222-222222222222","title":"Title","body":"Body","confirmedVisibility":"Internal","repository":{"provider":"github","organization":"https://github.com/acme","nativeRepositoryId":"42"}}""";

        // Act
        byte[] fingerprint = RegistrationFingerprint.ForIssue(command, s_repository);

        // Assert
        await Assert.That(fingerprint).IsEquivalentTo(SHA256.HashData(Encoding.UTF8.GetBytes(Layout)), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Changes the fingerprint when the title, the text, the confirmed visibility or the repository changes,
    /// so one operation key cannot stand for another issue.
    /// </summary>
    [Test]
    public async Task Fingerprint_AnyPartOfTheIntent_ChangesIt()
    {
        // Arrange
        var command = new OpenFindingIssue(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private, s_repository.NativeRepositoryId);
        byte[] original = RegistrationFingerprint.ForIssue(command, s_repository);

        // Act
        var actual = RegistrationFingerprint.ForIssue(command with { Title = "Other" }, s_repository);

        // Assert
        await Assert.That(actual).IsNotEqualTo(original);
        await Assert.That(RegistrationFingerprint.ForIssue(command with { Body = "Other" }, s_repository)).IsNotEqualTo(original);
        await Assert.That(RegistrationFingerprint.ForIssue(command with { ConfirmedVisibility = RepositoryVisibility.Public }, s_repository)).IsNotEqualTo(original);
        await Assert.That(RegistrationFingerprint.ForIssue(command, s_repository with { NativeRepositoryId = "43" })).IsNotEqualTo(original);
        await Assert.That(RegistrationFingerprint.ForIssue(command with { }, s_repository)).IsEquivalentTo(original, CollectionOrdering.Matching);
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
