using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.RowMappers;

/// <summary>
/// Maps between a context binding and the row that retains it.
/// </summary>
/// <remarks>The functions are pure and safe from any thread.</remarks>
internal static class ContextBindingRowMapper
{
    /// <summary>
    /// Builds the row of a new binding.
    /// </summary>
    /// <param name="binding">The admitted binding.</param>
    /// <returns>The row to add.</returns>
    internal static WorkspaceContextBindingRow ToRow(WorkspaceContextBinding binding) => new()
    {
        OrganizationId = binding.OrganizationId,
        Authority = binding.Reference.Authority,
        Scope = binding.Reference.Scope,
        ExternalId = binding.Reference.ExternalId,
        WorkspaceId = binding.WorkspaceId
    };

    /// <summary>
    /// Rebuilds a binding from its row.
    /// </summary>
    /// <param name="row">The stored row.</param>
    /// <returns>The binding.</returns>
    /// <exception cref="InvalidDataException">The row holds a reference or an identity that the domain does not admit.</exception>
    /// <remarks>
    /// The domain constructors validate with <see cref="WorkspaceRuleException"/>. Here the values come from
    /// the database and not from a caller, so a rejected value is damaged data and is reported as that.
    /// </remarks>
    internal static WorkspaceContextBinding ToBinding(WorkspaceContextBindingRow row)
    {
        try
        {
            return new(row.OrganizationId, row.WorkspaceId, new(row.Authority, row.Scope, row.ExternalId));
        }
        catch (WorkspaceRuleException error)
        {
            throw new InvalidDataException("A stored workspace context binding is invalid.", error);
        }
    }
}
