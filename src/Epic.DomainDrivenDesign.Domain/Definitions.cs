namespace Epic.DomainDrivenDesign.Domain;

/// <summary>
/// Retains the authored boundary without exposing aggregate mutation.
/// </summary>
public sealed record ContextDefinition(string Id, string Name, string Purpose, string Scope, string Exclusions, string Notes, string ReviewStatus, long Version = 0);

/// <summary>
/// Retains one definition within its owning bounded context.
/// </summary>
public sealed record ConceptDefinition(string Id, string ContextId, string Name, string Definition, string? Kind, string Notes, string ReviewStatus, long Version = 0);

/// <summary>
/// Keeps a field attached to its owning definition.
/// </summary>
public sealed record FieldDefinition(string Id, string ContextId, string ConceptId, string Name, string DataType, bool Required, string Notes, long Version = 0);

/// <summary>
/// Keeps both ends of a definition relationship within one context.
/// </summary>
public sealed record ConceptRelationship(string ContextId, string SourceId, string Role, string TargetId, string Kind);

/// <summary>
/// Reports a model invariant independently of storage and transport.
/// </summary>
public sealed class DefinitionRuleViolation(string message) : Exception(message);
