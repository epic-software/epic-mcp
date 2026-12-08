namespace Epic.Workspace.Domain;

/// <summary>
/// Identifies an external chat or project without depending on its provider.
/// </summary>
public sealed record WorkspaceContextReference
{
    /// <summary>
    /// Separates provider accounts whose external IDs may overlap.
    /// </summary>
    public string Authority { get; }
    /// <summary>
    /// Distinguishes a chat override from a project default.
    /// </summary>
    public string Scope { get; }
    /// <summary>
    /// Retains the external identifier with ordinal case sensitivity.
    /// </summary>
    public string ExternalId { get; }

    /// <summary>
    /// Rejects incomplete identities before they can reserve a binding.
    /// </summary>
    /// <param name="authority">A provider and account namespace, at most 256 characters.</param>
    /// <param name="scope">Thread or project, using the lowercase wire value.</param>
    /// <param name="externalId">An opaque external ID, at most 512 characters.</param>
    /// <exception cref="WorkspaceRuleException">A scope or external identity violates the link rules.</exception>
    public WorkspaceContextReference(string authority, string scope, string externalId)
    {
        Authority = Validate(authority, 256, nameof(authority));
        if (scope is not ("thread" or "project"))
        {
            throw new WorkspaceRuleException("Choose thread or project scope.", nameof(scope));
        }
        Scope = scope;
        ExternalId = Validate(externalId, 512, nameof(externalId));
    }

    private static string Validate(string value, int limit, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > limit
            || value.Any(character => char.IsControl(character) || character is '\u2028' or '\u2029'))
        {
            throw new WorkspaceRuleException($"Use a nonblank single-line identifier of at most {limit} characters.", parameter);
        }
        return value;
    }
}

/// <summary>
/// Gives one external context one workspace destination within its organization.
/// </summary>
public sealed record WorkspaceContextBinding
{
    /// <summary>
    /// Prevents links from crossing installation ownership.
    /// </summary>
    public Guid OrganizationId { get; }
    /// <summary>
    /// References the existing workspace without owning its repositories.
    /// </summary>
    public Guid WorkspaceId { get; }
    /// <summary>
    /// Defines the binding identity independently of its selected workspace.
    /// </summary>
    public WorkspaceContextReference Reference { get; }

    /// <summary>
    /// Keeps invalid destinations out of persistence operations.
    /// </summary>
    /// <param name="organizationId">A nonempty owning organization.</param>
    /// <param name="workspaceId">A nonempty workspace destination.</param>
    /// <param name="reference">The external chat or project identity.</param>
    /// <exception cref="WorkspaceRuleException">An identity is empty.</exception>
    /// <exception cref="ArgumentNullException">The reference is null.</exception>
    public WorkspaceContextBinding(Guid organizationId, Guid workspaceId, WorkspaceContextReference reference)
    {
        OrganizationId = WorkspaceGuard.Identity(organizationId, nameof(organizationId));
        WorkspaceId = WorkspaceGuard.Identity(workspaceId, nameof(workspaceId));
        Reference = reference ?? throw new ArgumentNullException(nameof(reference));
    }
}
