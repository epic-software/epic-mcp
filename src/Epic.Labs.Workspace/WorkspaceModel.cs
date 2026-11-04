namespace Epic.Labs.Workspace;

/// <summary>Captures the editable properties of a bounded context.</summary>
internal sealed record ContextInput(string? Name, string? Purpose, string? Scope, string? Exclusions, string? Notes, string? ReviewStatus);
/// <summary>Captures the editable properties of a concept.</summary>
internal sealed record ConceptInput(string? Name, string? Definition, string? Kind, string? Notes, string? ReviewStatus);
/// <summary>Captures the editable properties of a field.</summary>
internal sealed record FieldInput(string? Name, string? DataType, bool? Required, string? Notes);
/// <summary>Identifies a relationship by its role on the source definition.</summary>
internal sealed record RelationshipInput(string? Role, string? TargetId, string? Kind);

/// <summary>Defines the scope within which concepts can be linked.</summary>
internal sealed record Context(string Id, string Name, string Purpose, string Scope, string Exclusions, string Notes, string ReviewStatus);
/// <summary>Describes a definition within a single bounded context.</summary>
internal sealed record Concept(string Id, string ContextId, string Name, string Definition, string? Kind, string Notes, string ReviewStatus);
/// <summary>Identifies a field within its owning definition.</summary>
internal sealed record Field(string Id, string ContextId, string ConceptId, string Name, string DataType, bool Required, string Notes);
/// <summary>Links definitions within one bounded context.</summary>
internal sealed record Relationship(string ContextId, string SourceId, string Role, string TargetId, string Kind);

/// <summary>Gives the View a consistent model for navigation and rendering.</summary>
internal sealed record WorkspaceSnapshot(Context[] BoundedContexts, Concept[] Concepts, Relationship[] Relationships, Field[] Fields);
/// <summary>Returns both parts of a committed member creation.</summary>
internal sealed record MemberResult(Concept Concept, Relationship[] Relationships);
/// <summary>Reports input or model conflicts that the caller can correct.</summary>
internal sealed class WorkspaceModelException(string message) : Exception(message);
