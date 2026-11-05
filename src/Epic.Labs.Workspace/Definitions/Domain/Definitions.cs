namespace Epic.Labs.Workspace.Definitions.Domain;

/// <summary>
/// Retains the authored boundary without exposing aggregate mutation.
/// </summary>
internal sealed record ContextDefinition(string Id, string Name, string Purpose, string Scope, string Exclusions, string Notes, string ReviewStatus, long Version = 0);

/// <summary>
/// Retains one definition within its owning bounded context.
/// </summary>
internal sealed record ConceptDefinition(string Id, string ContextId, string Name, string Definition, string? Kind, string Notes, string ReviewStatus, long Version = 0);

/// <summary>
/// Keeps a field attached to its owning definition.
/// </summary>
internal sealed record FieldDefinition(string Id, string ContextId, string ConceptId, string Name, string DataType, bool Required, string Notes, long Version = 0);

/// <summary>
/// Keeps both ends of a definition relationship within one context.
/// </summary>
internal sealed record ConceptRelationship(string ContextId, string SourceId, string Role, string TargetId, string Kind);

/// <summary>
/// Reports a model invariant independently of storage and transport.
/// </summary>
internal sealed class DefinitionRuleViolation(string message) : Exception(message);
