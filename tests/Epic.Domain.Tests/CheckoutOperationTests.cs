using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Domain.Tests;

[Property("Requirement", "workspace-domain")]
public sealed class CheckoutOperationTests
{
    private const string Address = "https://github.com/fixture/library.git";

    private static readonly DateTimeOffset s_heartbeat = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid _workspaceId = Guid.NewGuid();

    private readonly Guid _hostId = Guid.NewGuid();

    [Test]
    public async Task Begin_FreeName_GivesARunningOperationWithANewIdAndTheGivenHeartbeat()
    {
        // Arrange

        // Act
        var actual = CheckoutOperation.Begin(_workspaceId, "Library", CheckoutOperationKind.Link, Address, _hostId, s_heartbeat);
        var other = CheckoutOperation.Begin(_workspaceId, "Library", CheckoutOperationKind.Link, Address, _hostId, s_heartbeat);

        // Assert
        await Assert.That(actual.Id).IsNotEqualTo(Guid.Empty);
        await Assert.That(actual.Id).IsNotEqualTo(other.Id);
        await Assert.That(actual.WorkspaceId).IsEqualTo(_workspaceId);
        await Assert.That(actual.CheckoutName).IsEqualTo("Library");
        await Assert.That(actual.Kind).IsEqualTo(CheckoutOperationKind.Link);
        await Assert.That(actual.Subject).IsEqualTo(Address);
        await Assert.That(actual.HostId).IsEqualTo(_hostId);
        await Assert.That(actual.Heartbeat).IsEqualTo(s_heartbeat);
        await Assert.That(actual.Failure).IsNull();
        await Assert.That(actual.HasFailed).IsFalse();
        await Assert.That(actual.Holds(s_heartbeat)).IsTrue();
    }

    [Test]
    [Arguments(true, false, "Library", CheckoutOperationKind.Link, Address)]
    [Arguments(false, true, "Library", CheckoutOperationKind.Link, Address)]
    [Arguments(false, false, null, CheckoutOperationKind.Link, Address)]
    [Arguments(false, false, "", CheckoutOperationKind.Link, Address)]
    [Arguments(false, false, " ", CheckoutOperationKind.Clone, Address)]
    [Arguments(false, false, "Library", (CheckoutOperationKind)99, Address)]
    [Arguments(false, false, "Library", CheckoutOperationKind.Change, Address)]
    [Arguments(false, false, "Library", CheckoutOperationKind.Change, "")]
    [Arguments(false, false, "Library", CheckoutOperationKind.Link, null)]
    [Arguments(false, false, "Library", CheckoutOperationKind.Link, " ")]
    [Arguments(false, false, "Library", CheckoutOperationKind.Clone, null)]
    [Arguments(false, false, "Library", CheckoutOperationKind.Clone, "")]
    public async Task Begin_InvalidRequest_ThrowsWorkspaceRuleException(bool emptyWorkspace, bool emptyHost, string? checkoutName,
        CheckoutOperationKind kind, string? subject)
    {
        // Arrange
        Guid workspaceId = emptyWorkspace ? Guid.Empty : _workspaceId;
        Guid hostId = emptyHost ? Guid.Empty : _hostId;

        // Act
        Func<CheckoutOperation> act = () => CheckoutOperation.Begin(workspaceId, checkoutName!, kind, subject, hostId, s_heartbeat);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
    }

    [Test]
    [Arguments(true, false, false, "Library", CheckoutOperationKind.Link, Address, null)]
    [Arguments(false, true, false, "Library", CheckoutOperationKind.Link, Address, null)]
    [Arguments(false, false, true, "Library", CheckoutOperationKind.Link, Address, null)]
    [Arguments(false, false, false, null, CheckoutOperationKind.Link, Address, null)]
    [Arguments(false, false, false, " ", CheckoutOperationKind.Link, Address, null)]
    [Arguments(false, false, false, "Library", (CheckoutOperationKind)(-1), Address, null)]
    [Arguments(false, false, false, "Library", CheckoutOperationKind.Change, Address, null)]
    [Arguments(false, false, false, "Library", CheckoutOperationKind.Link, null, null)]
    [Arguments(false, false, false, "Library", CheckoutOperationKind.Clone, " ", "Git failed.")]
    [Arguments(false, false, false, "Library", CheckoutOperationKind.Change, null, "Git failed.")]
    [Arguments(false, false, false, "Library", CheckoutOperationKind.Link, Address, "")]
    [Arguments(false, false, false, "Library", CheckoutOperationKind.Clone, Address, " ")]
    public async Task Restore_InvalidRetainedState_ThrowsWorkspaceRuleException(bool emptyId, bool emptyWorkspace, bool emptyHost,
        string? checkoutName, CheckoutOperationKind kind, string? subject, string? failure)
    {
        // Arrange
        Guid id = emptyId ? Guid.Empty : Guid.NewGuid();
        Guid workspaceId = emptyWorkspace ? Guid.Empty : _workspaceId;
        Guid hostId = emptyHost ? Guid.Empty : _hostId;

        // Act
        Func<CheckoutOperation> act = () =>
            CheckoutOperation.Restore(id, workspaceId, checkoutName!, kind, subject, hostId, s_heartbeat, failure);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
    }

    [Test]
    [Arguments(CheckoutOperationKind.Link, Address, null)]
    [Arguments(CheckoutOperationKind.Clone, Address, "Git failed.")]
    [Arguments(CheckoutOperationKind.Change, null, null)]
    public async Task Restore_ValidRetainedState_KeepsEveryValue(CheckoutOperationKind kind, string? subject, string? failure)
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        var actual = CheckoutOperation.Restore(id, _workspaceId, "Library", kind, subject, _hostId, s_heartbeat, failure);

        // Assert
        await Assert.That(actual.Id).IsEqualTo(id);
        await Assert.That(actual.WorkspaceId).IsEqualTo(_workspaceId);
        await Assert.That(actual.CheckoutName).IsEqualTo("Library");
        await Assert.That(actual.Kind).IsEqualTo(kind);
        await Assert.That(actual.Subject).IsEqualTo(subject);
        await Assert.That(actual.HostId).IsEqualTo(_hostId);
        await Assert.That(actual.Heartbeat).IsEqualTo(s_heartbeat);
        await Assert.That(actual.Failure).IsEqualTo(failure);
        await Assert.That(actual.HasFailed).IsEqualTo(failure is not null);
    }

    [Test]
    [Arguments("Library")]
    [Arguments("library")]
    [Arguments("Billing-Api.v2")]
    [Arguments("café")]
    public async Task NameKey_CheckoutName_EqualsTheKeyOfTheAssignmentWithThatName(string checkoutName)
    {
        // Arrange
        var workspace = new WorkspaceAggregate(_workspaceId, Guid.NewGuid(), "lab", "Lab");
        GitRepository repository = workspace.CreateRepository(checkoutName);
        var operation = CheckoutOperation.Begin(_workspaceId, checkoutName, CheckoutOperationKind.Change, null, _hostId, s_heartbeat);

        // Act
        string actual = CheckoutOperation.NameKey(checkoutName);

        // Assert
        await Assert.That(actual).IsEqualTo(repository.Assignment!.CheckoutNameKey);
        await Assert.That(operation.CheckoutNameKey).IsEqualTo(actual);
    }

    [Test]
    public async Task NameKey_DifferentLetterCase_GivesTheSameKey()
    {
        // Arrange

        // Act
        string actual = CheckoutOperation.NameKey("library");

        // Assert
        await Assert.That(actual).IsEqualTo(CheckoutOperation.NameKey("LIBRARY"));
        await Assert.That(() => CheckoutOperation.NameKey(null!)).ThrowsExactly<ArgumentNullException>();
    }

    [Test]
    [Arguments(false, -1L, true, false)]
    [Arguments(false, 0L, true, false)]
    [Arguments(false, 1L, false, true)]
    [Arguments(true, -1L, false, false)]
    [Arguments(true, 0L, false, false)]
    [Arguments(true, 1L, false, true)]
    public async Task Holds_AroundLeaseOrRetention_FollowsTheBoundary(bool failed, long ticksPastLimit, bool holds, bool stale)
    {
        // Arrange
        CheckoutOperation operation = Retained(CheckoutOperationKind.Link, Address, failed ? "Git failed." : null, s_heartbeat);
        TimeSpan limit = failed ? CheckoutOperation.FailureRetention : CheckoutOperation.Lease;
        DateTimeOffset now = s_heartbeat + limit + TimeSpan.FromTicks(ticksPastLimit);

        // Act
        bool actual = operation.Holds(now);

        // Assert
        await Assert.That(actual).IsEqualTo(holds);
        await Assert.That(operation.IsStale(now)).IsEqualTo(stale);
    }

    [Test]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task Holds_HeartbeatInTheFuture_HoldsWhileRunningAndIsNotStale(bool failed, bool holds)
    {
        // Arrange
        CheckoutOperation operation = Retained(CheckoutOperationKind.Clone, Address, failed ? "Git failed." : null, s_heartbeat);
        DateTimeOffset now = s_heartbeat - TimeSpan.FromHours(1);

        // Act
        bool actual = operation.Holds(now);

        // Assert
        await Assert.That(actual).IsEqualTo(holds);
        await Assert.That(operation.IsStale(now)).IsFalse();
    }

    [Test]
    public async Task Lease_AndFailureRetention_AreOneMinuteAndOneDay()
    {
        // Arrange

        // Act
        TimeSpan actual = CheckoutOperation.Lease;

        // Assert
        await Assert.That(actual).IsEqualTo(TimeSpan.FromMinutes(1));
        await Assert.That(CheckoutOperation.FailureRetention).IsEqualTo(TimeSpan.FromHours(24));
    }

    [Test]
    // A failed or abandoned operation leaves the name to whatever is asked.
    [Arguments("failed", CheckoutOperationKind.Link, Address, CheckoutOperationKind.Link, Address, CheckoutAdmission.Take)]
    [Arguments("failed", CheckoutOperationKind.Clone, Address, CheckoutOperationKind.Change, null, CheckoutAdmission.Take)]
    [Arguments("failed", CheckoutOperationKind.Link, Address, CheckoutOperationKind.Clone, "https://example.com/other.git", CheckoutAdmission.Take)]
    [Arguments("abandoned", CheckoutOperationKind.Link, Address, CheckoutOperationKind.Link, Address, CheckoutAdmission.Take)]
    [Arguments("abandoned", CheckoutOperationKind.Change, null, CheckoutOperationKind.Change, null, CheckoutAdmission.Take)]
    [Arguments("abandoned", CheckoutOperationKind.Clone, Address, CheckoutOperationKind.Link, "https://example.com/other.git", CheckoutAdmission.Take)]
    // A running link or clone is joined by the same request only.
    [Arguments("running", CheckoutOperationKind.Link, Address, CheckoutOperationKind.Link, Address, CheckoutAdmission.Join)]
    [Arguments("running", CheckoutOperationKind.Clone, Address, CheckoutOperationKind.Clone, Address, CheckoutAdmission.Join)]
    [Arguments("running", CheckoutOperationKind.Link, Address, CheckoutOperationKind.Link, "https://example.com/other.git", CheckoutAdmission.Refuse)]
    [Arguments("running", CheckoutOperationKind.Link, Address, CheckoutOperationKind.Link, "HTTPS://GITHUB.COM/FIXTURE/LIBRARY.GIT", CheckoutAdmission.Refuse)]
    [Arguments("running", CheckoutOperationKind.Link, Address, CheckoutOperationKind.Clone, Address, CheckoutAdmission.Refuse)]
    [Arguments("running", CheckoutOperationKind.Clone, Address, CheckoutOperationKind.Link, Address, CheckoutAdmission.Refuse)]
    [Arguments("running", CheckoutOperationKind.Link, Address, CheckoutOperationKind.Change, null, CheckoutAdmission.Refuse)]
    // A running change is never joined.
    [Arguments("running", CheckoutOperationKind.Change, null, CheckoutOperationKind.Change, null, CheckoutAdmission.Refuse)]
    [Arguments("running", CheckoutOperationKind.Change, null, CheckoutOperationKind.Link, Address, CheckoutAdmission.Refuse)]
    public async Task Admit_RetainedOperationAndRequest_DecidesTakeJoinOrRefuse(string state, CheckoutOperationKind retainedKind,
        string? retainedSubject, CheckoutOperationKind kind, string? subject, CheckoutAdmission expected)
    {
        // Arrange
        string? failure = state == "failed" ? "Git failed." : null;
        DateTimeOffset heartbeat = state == "abandoned" ? s_heartbeat - CheckoutOperation.Lease - TimeSpan.FromTicks(1) : s_heartbeat;
        CheckoutOperation retained = Retained(retainedKind, retainedSubject, failure, heartbeat);

        // Act
        CheckoutAdmission actual = retained.Admit(kind, subject, s_heartbeat);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    [Test]
    public async Task Renew_RunningOperation_MovesTheHeartbeat()
    {
        // Arrange
        var operation = CheckoutOperation.Begin(_workspaceId, "Library", CheckoutOperationKind.Change, null, _hostId, s_heartbeat);
        DateTimeOffset later = s_heartbeat + TimeSpan.FromSeconds(50);

        // Act
        operation.Renew(later);

        // Assert
        await Assert.That(operation.Heartbeat).IsEqualTo(later);
        await Assert.That(operation.Holds(later + CheckoutOperation.Lease)).IsTrue();
    }

    [Test]
    public async Task Renew_FailedOperation_ThrowsAndKeepsTheHeartbeat()
    {
        // Arrange
        CheckoutOperation operation = Retained(CheckoutOperationKind.Link, Address, "Git failed.", s_heartbeat);

        // Act
        Action act = () => operation.Renew(s_heartbeat + TimeSpan.FromSeconds(10));

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(operation.Heartbeat).IsEqualTo(s_heartbeat);
    }

    [Test]
    [Arguments(CheckoutOperationKind.Link)]
    [Arguments(CheckoutOperationKind.Clone)]
    public async Task Fail_LinkOrClone_SetsTheReasonAndTheHeartbeat(CheckoutOperationKind kind)
    {
        // Arrange
        var operation = CheckoutOperation.Begin(_workspaceId, "Library", kind, Address, _hostId, s_heartbeat);
        DateTimeOffset failedAt = s_heartbeat + TimeSpan.FromSeconds(30);

        // Act
        operation.Fail("Git failed.", failedAt);

        // Assert
        await Assert.That(operation.Failure).IsEqualTo("Git failed.");
        await Assert.That(operation.HasFailed).IsTrue();
        await Assert.That(operation.Heartbeat).IsEqualTo(failedAt);
        await Assert.That(operation.Holds(failedAt)).IsFalse();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task Fail_BlankReason_ThrowsAndKeepsTheOperationRunning(string? reason)
    {
        // Arrange
        var operation = CheckoutOperation.Begin(_workspaceId, "Library", CheckoutOperationKind.Link, Address, _hostId, s_heartbeat);

        // Act
        Action act = () => operation.Fail(reason!, s_heartbeat + TimeSpan.FromSeconds(30));

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(operation.HasFailed).IsFalse();
        await Assert.That(operation.Heartbeat).IsEqualTo(s_heartbeat);
    }

    [Test]
    public async Task Fail_Change_ThrowsAndKeepsTheOperationRunning()
    {
        // Arrange
        var operation = CheckoutOperation.Begin(_workspaceId, "Library", CheckoutOperationKind.Change, null, _hostId, s_heartbeat);

        // Act
        Action act = () => operation.Fail("Git failed.", s_heartbeat + TimeSpan.FromSeconds(30));

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(operation.HasFailed).IsFalse();
        await Assert.That(operation.Heartbeat).IsEqualTo(s_heartbeat);
    }

    private CheckoutOperation Retained(CheckoutOperationKind kind, string? subject, string? failure, DateTimeOffset heartbeat) =>
        CheckoutOperation.Restore(Guid.NewGuid(), _workspaceId, "Library", kind, subject, _hostId, heartbeat, failure);
}
