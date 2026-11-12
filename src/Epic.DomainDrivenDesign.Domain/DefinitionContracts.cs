namespace Epic.DomainDrivenDesign.Domain;

/// <summary>
/// Captures the editable properties of a bounded context.
/// </summary>
/// <remarks>Updates replace the authored fields and require ExpectedVersion. Null optional text clears it after normalization; this is not a partial patch.</remarks>
public sealed record ContextInput(string? Name, string? Purpose, string? Scope, string? Exclusions, string? Notes, string? ReviewStatus, long? ExpectedVersion = null);
/// <summary>
/// Captures the editable properties of a concept.
/// </summary>
/// <remarks>ExpectedVersion is required for updates and ignored for creation. Null Kind retains an unclassified definition.</remarks>
public sealed record ConceptInput(string? Name, string? Definition, string? Kind, string? Notes, string? ReviewStatus, long? ExpectedVersion = null);
/// <summary>
/// Captures the editable properties of a field.
/// </summary>
/// <remarks>Required must be supplied. Updates require ExpectedVersion; null optional notes become empty.</remarks>
public sealed record FieldInput(string? Name, string? DataType, bool? Required, string? Notes, long? ExpectedVersion = null);
/// <summary>
/// Identifies a relationship by its role on the source definition.
/// </summary>
public sealed record RelationshipInput(string? Role, string? TargetId, string? Kind);

/// <summary>
/// Gives the View a consistent model for navigation and rendering.
/// </summary>
public sealed record DefinitionSnapshot(ContextDefinition[] BoundedContexts, ConceptDefinition[] Concepts, ConceptRelationship[] Relationships, FieldDefinition[] Fields);
/// <summary>
/// Returns both parts of a committed member creation.
/// </summary>
public sealed record MemberResult(ConceptDefinition Concept, ConceptRelationship[] Relationships);
/// <summary>
/// Reports input or model conflicts that the caller can correct.
/// </summary>
public sealed class DefinitionEditException(string message, Exception? innerException = null) : Exception(message, innerException);
