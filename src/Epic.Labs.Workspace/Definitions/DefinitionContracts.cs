using Epic.Labs.Workspace.Definitions.Domain;

namespace Epic.Labs.Workspace.Definitions;

/// <summary>Captures the editable properties of a bounded context.</summary>
internal sealed record ContextInput(string? Name, string? Purpose, string? Scope, string? Exclusions, string? Notes, string? ReviewStatus, long? ExpectedVersion = null);
/// <summary>Captures the editable properties of a concept.</summary>
internal sealed record ConceptInput(string? Name, string? Definition, string? Kind, string? Notes, string? ReviewStatus, long? ExpectedVersion = null);
/// <summary>Captures the editable properties of a field.</summary>
internal sealed record FieldInput(string? Name, string? DataType, bool? Required, string? Notes, long? ExpectedVersion = null);
/// <summary>Identifies a relationship by its role on the source definition.</summary>
internal sealed record RelationshipInput(string? Role, string? TargetId, string? Kind);

/// <summary>Gives the View a consistent model for navigation and rendering.</summary>
internal sealed record DefinitionSnapshot(ContextDefinition[] BoundedContexts, ConceptDefinition[] Concepts, ConceptRelationship[] Relationships, FieldDefinition[] Fields);
/// <summary>Returns both parts of a committed member creation.</summary>
internal sealed record MemberResult(ConceptDefinition Concept, ConceptRelationship[] Relationships);
/// <summary>Reports input or model conflicts that the caller can correct.</summary>
internal sealed class DefinitionEditException(string message, Exception? innerException = null) : Exception(message, innerException);
