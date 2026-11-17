using Epic.Workspace.Data.Sql.Stores;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Gives one unit of work the stores that share its context.
/// </summary>
/// <remarks>
/// The stores are created here and not by the service container: they are bound to the context of exactly one
/// operation and must not outlive it. The context itself is not handed out; every query and every staged row
/// goes through a store. A session belongs to one operation and is not safe for concurrent use.
/// </remarks>
internal sealed class WorkspaceSession
{
    /// <summary>
    /// Binds the stores to the context of the operation.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    internal WorkspaceSession(WorkspaceDbContext db)
    {
        Workspaces = new WorkspaceStore(db);
        Repositories = new RepositoryStore(db);
        ContextBindings = new ContextBindingStore(db);
    }

    /// <summary>
    /// Looks up, lists and stages workspaces.
    /// </summary>
    internal WorkspaceStore Workspaces { get; }

    /// <summary>
    /// Looks up repositories, their hosted remotes and their checkouts.
    /// </summary>
    internal RepositoryStore Repositories { get; }

    /// <summary>
    /// Looks up, stages and removes context bindings.
    /// </summary>
    internal ContextBindingStore ContextBindings { get; }
}
