using Epic.Labs.Workspace.Definitions.Domain;

namespace Epic.Labs.Workspace.Definitions;

/// <summary>
/// Keeps use cases independent of database contexts while preserving atomic aggregate edits.
/// </summary>
internal interface IDefinitionStore
{
    /// <summary>
    /// Reads a consistent view across bounded contexts.
    /// </summary>
    DefinitionSnapshot Read(CancellationToken cancellationToken);

    /// <summary>
    /// Commits a validated new boundary.
    /// </summary>
    ContextDefinition Add(ContextDefinition context, CancellationToken cancellationToken);

    /// <summary>
    /// Commits all changes to one context together or discards them when editing fails.
    /// </summary>
    T Edit<T>(string contextId, Func<BoundedContext, T> edit, CancellationToken cancellationToken);
}
