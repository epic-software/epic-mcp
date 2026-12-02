namespace Epic.Designer.Domain;

/// <summary>
/// Retains the authored boundary without exposing aggregate mutation.
/// </summary>
public sealed record DomainDefinition(string Id, Guid WorkspaceId, string Name, string Purpose, string Scope, string Exclusions, string Notes, string ReviewStatus, long Version = 0);

/// <summary>
/// Retains one definition within its owning domain.
/// </summary>
public sealed record ConceptDefinition(string Id, string DomainId, string Name, string Definition, string? Kind, string Notes, string ReviewStatus, long Version = 0);

/// <summary>
/// Keeps a field attached to its owning definition.
/// </summary>
public sealed record FieldDefinition(string Id, string DomainId, string ConceptId, string Name, string DataType, bool Required, string Notes, long Version = 0);

/// <summary>
/// Keeps both ends of a definition relationship within one domain, at its current edit version.
/// </summary>
public sealed record ConceptRelationship(string DomainId, string SourceId, string Role, string TargetId, string Kind, long Version = 0);

/// <summary>
/// Reports a model invariant independently of storage and transport.
/// </summary>
public sealed class DefinitionRuleException(string message) : Exception(message);

/// <summary>
/// Reports an edit that was based on an earlier version of a definition.
/// </summary>
public sealed class DefinitionConflictException(string message) : Exception(message);
