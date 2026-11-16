using Epic.Workspace.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "workspace-context-links")]
public sealed class WorkspaceContextTests
{
    [Theory]
    [InlineData("", "thread", "id")]
    [InlineData("host", "session", "id")]
    [InlineData("host", "Thread", "id")]
    [InlineData("host", "project", " ")]
    [InlineData("host\naccount", "thread", "id")]
    [InlineData("host", "project", "id\u2028other")]
    public void Reference_RejectsIncompleteOrMultilineIdentities(string authority, string scope, string id) =>
        Assert.Throws<ArgumentException>(() => new WorkspaceContextReference(authority, scope, id));

    [Fact]
    public void Reference_RetainsOrdinalIdentityAndSeparatesScopesAndAuthorities()
    {
        var reference = new WorkspaceContextReference("provider/account", "thread", "Chat-A");
        Assert.Equal("Chat-A", reference.ExternalId);
        Assert.NotEqual(reference, new("provider/account", "thread", "chat-a"));
        Assert.NotEqual(reference, new("provider/account", "project", "Chat-A"));
        Assert.NotEqual(reference, new("provider/other", "thread", "Chat-A"));
        Assert.Throws<ArgumentException>(() => new WorkspaceContextReference(new string('a', 257), "thread", "id"));
        Assert.Throws<ArgumentException>(() => new WorkspaceContextReference("host", "thread", new string('x', 513)));
    }

    [Fact]
    public void Binding_RequiresAnExistingIdentityShapeWithoutOwningWorkspaceMembership()
    {
        var reference = new WorkspaceContextReference("host", "thread", "id");
        Assert.Throws<ArgumentException>(() => new WorkspaceContextBinding(Guid.Empty, Guid.NewGuid(), reference));
        Assert.Throws<ArgumentException>(() => new WorkspaceContextBinding(Guid.NewGuid(), Guid.Empty, reference));
        Assert.Throws<ArgumentNullException>(() => new WorkspaceContextBinding(Guid.NewGuid(), Guid.NewGuid(), null!));
    }
}
