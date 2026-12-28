using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Testing;

/// <summary>
/// Keeps use-case tests and SQLite on the same checkout-store contract.
/// </summary>
[Property("Requirement", "module-persistence-boundaries")]
public abstract class WorkspaceCheckoutStoreContract
{
    internal Guid Workspace { get; } = Guid.NewGuid();
    internal Guid OtherWorkspace { get; } = Guid.NewGuid();

    internal abstract Task PrepareAsync(CancellationToken cancellationToken);
    internal abstract IWorkspaceCheckoutStore Open(WorkspaceAccess access);

    /// <summary>
    /// A failed use case leaves previously committed operations as it found them.
    /// </summary>
    [Test]
    public async Task Write_WhenCallbackThrows_RollsBackStagedOperations(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        IWorkspaceCheckoutStore store = Open(WorkspaceAccess.Unrestricted);
        Save(store, Workspace, "retained", cancellationToken);

        var failure = new InvalidOperationException("The use case stopped.");
        InvalidOperationException actual = (await Assert.That(() => store.Write<bool>(writer =>
        {
            writer.Save(NewOperation(Workspace, "discarded"));
            throw failure;
        }, cancellationToken)).ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(actual).IsSameReferenceAs(failure);
        CheckoutOperation retained = await Assert.That(store.Read(reader => reader.Operations(Workspace), cancellationToken)).HasSingleItem();
        await Assert.That(retained.CheckoutName).IsEqualTo("retained");
    }

    /// <summary>
    /// Opening a scoped reader and writer preserves the access of handles already open.
    /// </summary>
    [Test]
    public async Task Operations_RespectWorkspaceLimitAcrossReadsAndWrites(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        IWorkspaceCheckoutStore unrestricted = Open(WorkspaceAccess.Unrestricted);
        Save(unrestricted, OtherWorkspace, "hidden", cancellationToken);

        IWorkspaceCheckoutStore limited = Open(WorkspaceAccess.Only(Workspace));
        await Assert.That(limited.Read(reader => reader.Find(OtherWorkspace), cancellationToken)).IsNull();
        await Assert.That(limited.Read(reader => reader.Operations(OtherWorkspace), cancellationToken)).IsEmpty();
        await Assert.That(() => Save(limited, OtherWorkspace, "new", cancellationToken)).ThrowsExactly<InvalidOperationException>();

        CheckoutOperation retained = await Assert.That(unrestricted.Read(reader => reader.Operations(OtherWorkspace), cancellationToken)).HasSingleItem();
        await Assert.That(retained.CheckoutName).IsEqualTo("hidden");
    }

    /// <summary>
    /// Checkout operation traversal uses checkout name order independently of insertion order.
    /// </summary>
    [Test]
    public async Task Operations_AreOrderedByCheckoutNameKey(CancellationToken cancellationToken)
    {
        await PrepareAsync(cancellationToken);
        IWorkspaceCheckoutStore store = Open(WorkspaceAccess.Unrestricted);
        Save(store, Workspace, "Zulu", cancellationToken);
        Save(store, Workspace, "alpha", cancellationToken);

        string[] names = store.Read(reader => reader.Operations(Workspace).Select(operation => operation.CheckoutName).ToArray(), cancellationToken);

        await Assert.That(names).IsEquivalentTo(["alpha", "Zulu"], CollectionOrdering.Matching);
    }

    private static void Save(IWorkspaceCheckoutStore store, Guid workspace, string name, CancellationToken cancellationToken) =>
        store.Write(writer =>
        {
            writer.Save(NewOperation(workspace, name));
            return true;
        }, cancellationToken);

    private static CheckoutOperation NewOperation(Guid workspace, string name) =>
        CheckoutOperation.Begin(workspace, name, CheckoutOperationKind.Change, null, Guid.NewGuid(),
            new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));
}
