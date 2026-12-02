using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Supplies the authored details and the version reviewed before an edit.
/// </summary>
public sealed record DomainInput(string Name, string Purpose, string? Scope, string? Exclusions, string? Notes,
    string ReviewStatus, long? ExpectedVersion = null);

/// <summary>
/// Supplies a concept definition, including an optional classification.
/// </summary>
public sealed record ConceptInput(string Name, string Definition, string? Kind, string? Notes, string ReviewStatus,
    long? ExpectedVersion = null);

/// <summary>
/// Supplies the editable properties of a field in a concept.
/// </summary>
public sealed record FieldInput(string Name, string DataType, [property: JsonRequired] bool Required, string? Notes, long? ExpectedVersion = null);

/// <summary>
/// Keeps the domain identity visible to callers editing its model.
/// </summary>
public sealed record DomainDetail(string Id, Guid WorkspaceId, string Name, string Purpose, string Scope, string Exclusions, string Notes,
    string ReviewStatus, long Version);

/// <summary>
/// Describes one modeled concept without exposing aggregate mutation.
/// </summary>
public sealed record ConceptDetail(string Id, string DomainId, string Name, string Definition, string? Kind, string Notes,
    string ReviewStatus, long Version);

/// <summary>
/// Describes a concept field at its current edit version.
/// </summary>
public sealed record FieldDetail(string Id, string DomainId, string ConceptId, string Name, string DataType, bool Required,
    string Notes, long Version);

/// <summary>
/// Identifies an authored link by its role on the source concept, at its current edit version.
/// </summary>
public sealed record RelationshipDetail(string DomainId, string SourceId, string Role, string TargetId, string Kind, long Version);

/// <summary>
/// Presents the committed definitions and relationships together.
/// </summary>
public sealed record DomainModel(DomainDetail Domain, ConceptDetail[] Concepts, FieldDetail[] Fields, RelationshipDetail[] Relationships);
