namespace Epic.DomainDrivenDesign.Domain;

/// <summary>
/// Keeps use cases independent of database contexts while preserving atomic aggregate edits.
/// </summary>
public interface IDefinitionStorageService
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
    /// <typeparam name="T">The result produced by the admitted aggregate edit.</typeparam>
    /// <param name="contextId">The retained context identity to load and update.</param>
    /// <param name="edit">A synchronous edit callback that must not escape the aggregate or perform external side effects.</param>
    /// <param name="cancellationToken">Cancels loading and persistence before commit.</param>
    /// <returns>The callback result only after all aggregate changes commit.</returns>
    /// <remarks>The adapter owns the unit of work and must discard tracked changes when the callback fails.</remarks>
    T Edit<T>(string contextId, Func<BoundedContext, T> edit, CancellationToken cancellationToken);
}
