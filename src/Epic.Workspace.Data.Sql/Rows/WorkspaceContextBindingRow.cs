namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores the workspace that one external chat or project is bound to.
/// </summary>
/// <remarks>The organization and the three parts of the external reference form the key.</remarks>
internal sealed class WorkspaceContextBindingRow
{
    /// <summary>
    /// The organization the binding belongs to. Part of the key.
    /// </summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// The provider and account namespace of the external identity. Part of the key.
    /// </summary>
    public required string Authority { get; init; }

    /// <summary>
    /// Thread or project, in the lowercase form the domain uses. Part of the key.
    /// </summary>
    public required string Scope { get; init; }

    /// <summary>
    /// The external identity, compared ordinally. Part of the key.
    /// </summary>
    public required string ExternalId { get; init; }

    /// <summary>
    /// The workspace the context is bound to. A later link replaces it.
    /// </summary>
    public required Guid WorkspaceId { get; set; }
}
