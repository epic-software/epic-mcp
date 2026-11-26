using Epic.Workspace.Data.Sql.RowMappers;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.Stores;

/// <summary>
/// Looks up, stages and removes the bindings of external contexts to workspaces.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class ContextBindingStore(WorkspaceDbContext db)
{
    /// <summary>
    /// Finds the binding of one external context.
    /// </summary>
    /// <param name="organizationId">The organization the binding belongs to.</param>
    /// <param name="reference">The external chat or project.</param>
    /// <returns>The row, or null when the context is not bound. Inside a write the row is tracked.</returns>
    internal WorkspaceContextBindingRow? Find(Guid organizationId, WorkspaceContextReference reference) =>
        db.WorkspaceContextBindings.SingleOrDefault(row => row.OrganizationId == organizationId
            && row.Authority == reference.Authority
            && row.Scope == reference.Scope
            && row.ExternalId == reference.ExternalId);

    /// <summary>
    /// Finds the bindings of several external contexts.
    /// </summary>
    /// <param name="organizationId">The organization the bindings belong to.</param>
    /// <param name="references">The external chats and projects.</param>
    /// <returns>One row per bound context, in the order of <paramref name="references"/>.</returns>
    /// <remarks>
    /// Each reference is looked up by the full key. The lookups run in the transaction of the operation,
    /// so together they read one committed state.
    /// </remarks>
    internal WorkspaceContextBindingRow[] List(Guid organizationId, IEnumerable<WorkspaceContextReference> references) =>
        references.Distinct()
            .Select(reference => Find(organizationId, reference))
            .OfType<WorkspaceContextBindingRow>()
            .ToArray();

    /// <summary>
    /// Stages a new binding.
    /// </summary>
    /// <param name="binding">The admitted binding.</param>
    /// <remarks>Call it under the writer lock, after <see cref="Find"/> said the context is not bound.</remarks>
    internal void Add(WorkspaceContextBinding binding) => db.WorkspaceContextBindings.Add(ContextBindingRowMapper.ToRow(binding));

    /// <summary>
    /// Stages the removal of a binding.
    /// </summary>
    /// <param name="binding">The tracked row of the binding.</param>
    internal void Remove(WorkspaceContextBindingRow binding) => db.WorkspaceContextBindings.Remove(binding);
}
