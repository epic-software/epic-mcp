using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Domain.Tests;

[Property("Requirement", "workspace-domain")]
public sealed class RepositoryRelinkTests
{
    private static readonly Uri s_address = new("https://github.com/acme/billing.git");
    private static readonly Uri s_renamedAddress = new("https://github.com/acme/invoicing.git");
    private static readonly RepositoryIdentity s_identity = new("github", "acme", "billing-id");

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly ProviderConnection _connection;
    private readonly WorkspaceAggregate _workspace;

    public RepositoryRelinkTests()
    {
        _connection = new(Guid.NewGuid(), _organizationId, RemoteProvider.GitHub, new Uri("https://api.github.com"));
        _workspace = NewWorkspace("lab");
        _workspace.ChooseFolder(OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab");
    }

    [Test]
    public async Task Decide_NoRetainedRepositoryHasTheOrigin_MakesTheCandidateANewRepository()
    {
        // Arrange
        GitRepository candidate = Hosted(s_address);
        GitRepository unrelated = Hosted(new Uri("https://github.com/acme/other.git"), new("github", "acme", "other-id"));
        GitRepository withoutOrigin = NewRepository();

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", candidate, [unrelated]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.New);
        await Assert.That(actual.Repository).IsSameReferenceAs(candidate);
        await Assert.That(actual.Assignment).IsNull();
        var local = RepositoryRelink.Decide(_workspace, "local", withoutOrigin, [unrelated, CloneOnly(s_address)]);
        await Assert.That(local.Outcome).IsEqualTo(RepositoryRelinkOutcome.New);
        await Assert.That(local.Repository).IsSameReferenceAs(withoutOrigin);
    }

    [Test]
    public async Task Decide_RetainedRepositoryPinnedToTheSameNativeRepository_ReturnsItAfterARename()
    {
        // Arrange
        GitRepository retained = Retained(Hosted(s_address));
        GitRepository candidate = Hosted(s_renamedAddress, new("github", "acme-renamed", "billing-id"), "acme-renamed/invoicing");

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "invoicing", candidate, [retained]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.Relink);
        await Assert.That(actual.Repository).IsSameReferenceAs(retained);
    }

    [Test]
    public async Task Decide_HostedOriginWithoutAPin_MatchesAnAddressOnlyOfARepositoryWithoutHostedRemotes()
    {
        // Arrange
        GitRepository candidate = Hosted(s_address);
        GitRepository cloneOnly = Retained(CloneOnly(s_address));
        GitRepository pinnedElsewhere = Hosted(s_address, new("github", "acme", "replaced-id"));

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", candidate, [cloneOnly]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.Relink);
        await Assert.That(actual.Repository).IsSameReferenceAs(cloneOnly);
        var contradicted = RepositoryRelink.Decide(_workspace, "billing", candidate, [pinnedElsewhere]);
        await Assert.That(contradicted.Outcome).IsEqualTo(RepositoryRelinkOutcome.New);
        await Assert.That(contradicted.Repository).IsSameReferenceAs(candidate);
    }

    [Test]
    public async Task Decide_PinnedRepositoryAndAddressMatch_PrefersThePin()
    {
        // Arrange
        GitRepository pinned = Retained(Hosted(s_renamedAddress));
        GitRepository sameAddress = CloneOnly(s_address);
        GitRepository candidate = Hosted(s_address);

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", candidate, [sameAddress, pinned]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.Relink);
        await Assert.That(actual.Repository).IsSameReferenceAs(pinned);
    }

    [Test]
    public async Task Decide_CloneOnlyOrigin_RequiresProviderVerificationBeforeRestoringHostedHistory()
    {
        // Arrange
        GitRepository retained = Retained(Hosted(s_address));
        GitRepository candidate = CloneOnly(s_address);

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", candidate, [retained]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.HostedIdentityRequired);
        await Assert.That(actual.Repository).IsNull();
    }

    [Test]
    public async Task Decide_SeveralRetainedRepositoriesShareTheOrigin_ChoosesNone()
    {
        // Arrange
        GitRepository first = Retained(CloneOnly(s_address));
        GitRepository second = CloneOnly(s_address);
        GitRepository candidate = CloneOnly(s_address);

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", candidate, [first, second]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.Ambiguous);
        await Assert.That(actual.Repository).IsNull();
        var listedTwice = RepositoryRelink.Decide(_workspace, "billing", candidate, [first, first]);
        await Assert.That(listedTwice.Outcome).IsEqualTo(RepositoryRelinkOutcome.Relink);
    }

    [Test]
    public async Task Decide_MatchedRepositoryIsAssigned_IsRefusedWhereverItIsAssigned()
    {
        // Arrange
        GitRepository elsewhere = CloneOnly(s_address);
        NewWorkspace("other").AssignRepository(elsewhere, "billing");
        GitRepository here = CloneOnly(s_renamedAddress);
        _workspace.Link(here, "invoicing");

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", CloneOnly(s_address), [elsewhere]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.RepositoryAssigned);
        await Assert.That(actual.Repository).IsNull();
        var underAnotherName = RepositoryRelink.Decide(_workspace, "second-clone", CloneOnly(s_renamedAddress), [here]);
        await Assert.That(underAnotherName.Outcome).IsEqualTo(RepositoryRelinkOutcome.RepositoryAssigned);
    }

    [Test]
    public async Task Decide_ReleasedRepository_KeepsItsOriginalOwner()
    {
        GitRepository retained = Retained(CloneOnly(s_address));
        WorkspaceAggregate other = NewWorkspace("other");
        GitRepository candidate = CloneOnly(s_address);

        var foreign = RepositoryRelink.Decide(other, "billing", candidate, [retained]);
        var own = RepositoryRelink.Decide(_workspace, "billing", candidate, [retained]);

        await Assert.That(retained.OwnerWorkspaceId).IsEqualTo(_workspace.Id);
        await Assert.That(foreign.Outcome).IsEqualTo(RepositoryRelinkOutcome.RepositoryAssigned);
        await Assert.That(foreign.Repository).IsNull();
        await Assert.That(() => other.AssignRepository(retained, "billing")).ThrowsExactly<InvalidOperationException>();
        await Assert.That(own.Repository).IsSameReferenceAs(retained);
    }

    [Test]
    public async Task Decide_WorkspaceManagesTheCloneUnderThisName_ReportsItAsLinked()
    {
        // Arrange
        GitRepository linked = Hosted(s_address);
        WorkspaceRepository assignment = _workspace.Link(linked, "billing");
        GitRepository withoutOrigin = NewRepository();

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", Hosted(s_address), [linked]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.AlreadyLinked);
        await Assert.That(actual.Assignment).IsSameReferenceAs(assignment);
        await Assert.That(actual.Repository).IsSameReferenceAs(linked);
        var local = RepositoryRelink.Decide(_workspace, "billing", withoutOrigin, []);
        await Assert.That(local.Outcome).IsEqualTo(RepositoryRelinkOutcome.AlreadyLinked);
        await Assert.That(local.Assignment).IsSameReferenceAs(assignment);
        await Assert.That(local.Repository).IsNull();
    }

    [Test]
    public async Task Decide_NameHeldByAnotherCheckout_IsRefused()
    {
        // Arrange
        GitRepository linked = Hosted(s_address);
        _workspace.Link(linked, "billing");
        string externalPath = OperatingSystem.IsWindows() ? @"C:\elsewhere\tools" : "/elsewhere/tools";
        _workspace.CreateRepository("tools", placement: CheckoutPlacement.External(externalPath));
        GitRepository anotherOrigin = Hosted(s_renamedAddress, new("github", "acme", "invoicing-id"), "acme/invoicing");

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", anotherOrigin, [linked]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.NameTaken);
        await Assert.That(actual.Assignment).IsNull();
        var external = RepositoryRelink.Decide(_workspace, "tools", NewRepository(), []);
        await Assert.That(external.Outcome).IsEqualTo(RepositoryRelinkOutcome.NameTaken);
    }

    [Test]
    public async Task Decide_NameDiffersByLetterCaseOnly_FollowsTheHostsFolderRule()
    {
        // Arrange
        GitRepository linked = Hosted(s_address);
        _workspace.Link(linked, "Billing");
        RepositoryRelinkOutcome expected = OperatingSystem.IsWindows()
            ? RepositoryRelinkOutcome.AlreadyLinked
            : RepositoryRelinkOutcome.NameTaken;

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", Hosted(s_address), [linked]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(expected);
    }

    [Test]
    public async Task Decide_RetainedRepositoryOfAnotherOrganization_IsIgnored()
    {
        // Arrange
        var foreign = new GitRepository(Guid.NewGuid(), Guid.NewGuid());
        foreign.LinkRemote(s_address);
        GitRepository candidate = CloneOnly(s_address);

        // Act
        var actual = RepositoryRelink.Decide(_workspace, "billing", candidate, [foreign]);

        // Assert
        await Assert.That(actual.Outcome).IsEqualTo(RepositoryRelinkOutcome.New);
        await Assert.That(actual.Repository).IsSameReferenceAs(candidate);
    }

    [Test]
    public async Task Decide_ForeignCandidateOrUnsafeName_IsRejected()
    {
        // Arrange
        var foreign = new GitRepository(Guid.NewGuid(), Guid.NewGuid());

        // Act
        Func<RepositoryRelink> act = () => RepositoryRelink.Decide(_workspace, "billing", foreign, []);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => RepositoryRelink.Decide(_workspace, "nested/billing", NewRepository(), [])).ThrowsExactly<WorkspaceRuleException>();
    }

    private WorkspaceAggregate NewWorkspace(string code) => new(Guid.NewGuid(), _organizationId, code, "Lab");

    private GitRepository Retained(GitRepository repository)
    {
        _workspace.AssignRepository(repository, "retained");
        _workspace.UnassignRepository(repository);
        return repository;
    }

    private GitRepository NewRepository() => new(Guid.NewGuid(), _organizationId);

    private GitRepository CloneOnly(Uri address)
    {
        GitRepository repository = NewRepository();
        repository.LinkRemote(address);
        return repository;
    }

    private GitRepository Hosted(Uri address, RepositoryIdentity? identity = null, string locator = "acme/billing")
    {
        GitRepository repository = NewRepository();
        repository.LinkHostedRemote(address, _connection, locator, identity ?? s_identity);
        return repository;
    }
}
