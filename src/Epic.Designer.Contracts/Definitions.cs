using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Supplies the authored details and the version reviewed before an edit.
/// </summary>
/// <param name="Name">Display name of the context, at most 200 characters.</param>
/// <param name="Purpose">What the context is for, in plain words. Required.</param>
/// <param name="Scope">What the context covers. Null or empty for none.</param>
/// <param name="Exclusions">What the context deliberately leaves out. Null or empty for none.</param>
/// <param name="Notes">Free notes for readers. Null or empty for none.</param>
/// <param name="ReviewStatus">Draft while the definition is being worked on, Approved once it is agreed.</param>
/// <param name="ExpectedVersion">Version of the context as last read. Required when editing; omit when creating.</param>
public sealed record DomainInput(
    string Name,
    string Purpose,
    string? Scope,
    string? Exclusions,
    string? Notes,
    [property: AllowedValues("Draft", "Approved")] string ReviewStatus,
    long? ExpectedVersion = null);

/// <summary>
/// Supplies a concept definition, including an optional classification.
/// </summary>
/// <param name="Name">Name of the concept, unique in its context regardless of letter case, at most 200 characters.</param>
/// <param name="Definition">What the concept means in the business, in plain words. Required.</param>
/// <param name="Kind">Classification of the concept: exactly AggregateRoot, Entity or ValueObject. Null leaves it unclassified; only a classified concept can contain others.</param>
/// <param name="Notes">Free notes for readers. Null or empty for none.</param>
/// <param name="ReviewStatus">Draft while the definition is being worked on, Approved once it is agreed.</param>
/// <param name="ExpectedVersion">Version of the concept as last read. Required when editing; omit when creating.</param>
public sealed record ConceptInput(
    string Name,
    string Definition,
    string? Kind,
    string? Notes,
    [property: AllowedValues("Draft", "Approved")] string ReviewStatus,
    long? ExpectedVersion = null);

/// <summary>
/// Supplies the editable properties of a field in a concept.
/// </summary>
/// <param name="Name">Name of the field, unique in its concept regardless of letter case, at most 200 characters.</param>
/// <param name="DataType">Data type of the field as free text, such as string, decimal or Money, at most 120 characters.</param>
/// <param name="Required">True when every instance of the concept must have a value for this field. Always send true or false.</param>
/// <param name="Notes">Free notes for readers. Null or empty for none.</param>
/// <param name="ExpectedVersion">Version of the field as last read. Required when editing; omit when creating.</param>
public sealed record FieldInput(
    string Name,
    string DataType,
    [property: JsonRequired] bool Required,
    string? Notes,
    long? ExpectedVersion = null);

/// <summary>
/// Keeps the domain identity visible to callers editing its model.
/// </summary>
/// <param name="Id">Context ID.</param>
/// <param name="WorkspaceId">ID of the workspace that owns the context.</param>
/// <param name="Name">Display name of the context.</param>
/// <param name="Purpose">What the context is for.</param>
/// <param name="Scope">What the context covers; empty when none is recorded.</param>
/// <param name="Exclusions">What the context leaves out; empty when none is recorded.</param>
/// <param name="Notes">Free notes; empty when none are recorded.</param>
/// <param name="ReviewStatus">Draft or Approved.</param>
/// <param name="Version">Current version.</param>
public sealed record DomainDetail(
    string Id,
    Guid WorkspaceId,
    string Name,
    string Purpose,
    string Scope,
    string Exclusions,
    string Notes,
    string ReviewStatus,
    long Version);

/// <summary>
/// Describes one modeled concept without exposing aggregate mutation.
/// </summary>
/// <param name="Id">Concept ID.</param>
/// <param name="DomainId">ID of the context that owns the concept.</param>
/// <param name="Name">Name of the concept.</param>
/// <param name="Definition">What the concept means in the business.</param>
/// <param name="Kind">AggregateRoot, Entity or ValueObject; null when the concept is unclassified.</param>
/// <param name="Notes">Free notes; empty when none are recorded.</param>
/// <param name="ReviewStatus">Draft or Approved.</param>
/// <param name="Version">Current version.</param>
public sealed record ConceptDetail(
    string Id,
    string DomainId,
    string Name,
    string Definition,
    string? Kind,
    string Notes,
    string ReviewStatus,
    long Version);

/// <summary>
/// Describes a concept field at its current edit version.
/// </summary>
/// <param name="Id">Field ID.</param>
/// <param name="DomainId">ID of the context that owns the field.</param>
/// <param name="ConceptId">ID of the concept that owns the field.</param>
/// <param name="Name">Name of the field.</param>
/// <param name="DataType">Data type of the field as authored.</param>
/// <param name="Required">True when every instance of the concept must have a value for this field.</param>
/// <param name="Notes">Free notes; empty when none are recorded.</param>
/// <param name="Version">Current version.</param>
public sealed record FieldDetail(
    string Id,
    string DomainId,
    string ConceptId,
    string Name,
    string DataType,
    bool Required,
    string Notes,
    long Version);

/// <summary>
/// Identifies an authored link by its role on the source concept, at its current edit version.
/// </summary>
/// <param name="DomainId">ID of the context that owns both concepts.</param>
/// <param name="SourceId">ID of the concept that holds the role.</param>
/// <param name="Role">Name of the role on the source concept; with sourceId it identifies the relationship.</param>
/// <param name="TargetId">ID of the concept the role points to.</param>
/// <param name="Kind">Contains when the source owns the target, References when it only points to it.</param>
/// <param name="Version">Current version.</param>
public sealed record RelationshipDetail(
    string DomainId,
    string SourceId,
    string Role,
    string TargetId,
    string Kind,
    long Version);

/// <summary>
/// Presents the committed definitions and relationships together.
/// </summary>
/// <param name="Domain">The context definition.</param>
/// <param name="Concepts">Every concept of the context.</param>
/// <param name="Fields">Every field of every concept of the context.</param>
/// <param name="Relationships">Every relationship between concepts of the context.</param>
public sealed record DomainModel(
    DomainDetail Domain,
    ConceptDetail[] Concepts,
    FieldDetail[] Fields,
    RelationshipDetail[] Relationships);
