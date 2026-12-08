using Epic.Primitives;
using Epic.Workspace.Domain;

namespace Epic.Domain.Tests;

/// <summary>
/// Checks Workspace link identity rules with in-memory context references.
/// </summary>
[Property("Requirement", "workspace-context-links")]
public sealed class WorkspaceContextTests
{
    private WorkspaceContextReference Sut { get; } = new WorkspaceContextReference("host", "thread", "id");

    /// <summary>
    /// Rejects invalid caller-supplied context identifiers with a declared input failure.
    /// </summary>
    [Test]
    [Arguments("", "thread", "id")]
    [Arguments("host", "session", "id")]
    [Arguments("host", "Thread", "id")]
    [Arguments("host", "project", " ")]
    [Arguments("host\naccount", "thread", "id")]
    [Arguments("host", "project", "id\u2028other")]
    public async Task Reference_RejectsIncompleteOrMultilineIdentities(string authority, string scope, string id)
    {
        // Arrange

        // Act
        Func<WorkspaceContextReference> act = () => new WorkspaceContextReference(authority, scope, id);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
    }

    /// <summary>
    /// Preserves ordinal identities within bounded, independent authorities and scopes.
    /// </summary>
    [Test]
    public async Task Reference_RetainsOrdinalIdentityAndSeparatesScopesAndAuthorities()
    {
        // Arrange

        // Act
        var reference = new WorkspaceContextReference("provider/account", "thread", "Chat-A");

        // Assert
        await Assert.That(reference.ExternalId).IsEqualTo("Chat-A");
        await Assert.That(new WorkspaceContextReference("provider/account", "thread", "chat-a")).IsNotEqualTo(reference);
        await Assert.That(new WorkspaceContextReference("provider/account", "project", "Chat-A")).IsNotEqualTo(reference);
        await Assert.That(new WorkspaceContextReference("provider/other", "thread", "Chat-A")).IsNotEqualTo(reference);
        await Assert.That(() => new WorkspaceContextReference(new string('a', 257), "thread", "id")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new WorkspaceContextReference("host", "thread", new string('x', 513))).ThrowsExactly<InputRuleException>();
    }

    [Test]
    public async Task Binding_RequiresAnExistingIdentityShapeWithoutOwningWorkspaceMembership()
    {
        // Arrange
        WorkspaceContextReference reference = Sut;

        // Act
        Func<WorkspaceContextBinding> act = () => new WorkspaceContextBinding(Guid.Empty, Guid.NewGuid(), reference);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(() => new WorkspaceContextBinding(Guid.NewGuid(), Guid.Empty, reference)).ThrowsExactly<ArgumentException>();
        await Assert.That(() => new WorkspaceContextBinding(Guid.NewGuid(), Guid.NewGuid(), null!)).ThrowsExactly<ArgumentNullException>();
    }
}
