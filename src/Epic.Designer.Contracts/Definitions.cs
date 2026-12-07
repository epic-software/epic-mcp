using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Epic.Designer.Contracts;

/// <summary>
/// Supplies the authored details and the version reviewed before an edit.
/// </summary>
/// <remarks>
/// The member descriptions are what a model reads in the input schema of the tool that takes this record.
/// </remarks>
public sealed record DomainInput(
    [property: Description("Display name of the context, at most 200 characters.")] string Name,
    [property: Description("What the context is for, in plain words. Required.")] string Purpose,
    [property: Description("What the context covers. Null or empty for none.")] string? Scope,
    [property: Description("What the context deliberately leaves out. Null or empty for none.")] string? Exclusions,
    [property: Description("Free notes for readers. Null or empty for none.")] string? Notes,
    [property: Description("Draft while the definition is being worked on, Approved once it is agreed.")]
    [property: AllowedValues("Draft", "Approved")] string ReviewStatus,
    [property: Description("Version of the context as last read from designer_domain_list or designer_domain_read. Required when editing; omit when creating.")]
    long? ExpectedVersion = null);

/// <summary>
/// Supplies a concept definition, including an optional classification.
/// </summary>
public sealed record ConceptInput(
    [property: Description("Name of the concept, unique in its context regardless of letter case, at most 200 characters.")] string Name,
    [property: Description("What the concept means in the business, in plain words. Required.")] string Definition,
    [property: Description("Classification of the concept: exactly AggregateRoot, Entity or ValueObject. Null leaves it unclassified; only a classified concept can contain others.")]
    string? Kind,
    [property: Description("Free notes for readers. Null or empty for none.")] string? Notes,
    [property: Description("Draft while the definition is being worked on, Approved once it is agreed.")]
    [property: AllowedValues("Draft", "Approved")] string ReviewStatus,
    [property: Description("Version of the concept as last read from designer_domain_read. Required when editing; omit when creating.")]
    long? ExpectedVersion = null);

/// <summary>
/// Supplies the editable properties of a field in a concept.
/// </summary>
public sealed record FieldInput(
    [property: Description("Name of the field, unique in its concept regardless of letter case, at most 200 characters.")] string Name,
    [property: Description("Data type of the field as free text, such as string, decimal or Money, at most 120 characters.")] string DataType,
    [property: Description("True when every instance of the concept must have a value for this field. Always send true or false.")]
    [property: JsonRequired] bool Required,
    [property: Description("Free notes for readers. Null or empty for none.")] string? Notes,
    [property: Description("Version of the field as last read from designer_domain_read. Required when editing; omit when creating.")]
    long? ExpectedVersion = null);

/// <summary>
/// Keeps the domain identity visible to callers editing its model.
/// </summary>
public sealed record DomainDetail(
    [property: Description("Context ID. Pass it as domainId to other Designer tools.")] string Id,
    [property: Description("ID of the workspace that owns the context.")] Guid WorkspaceId,
    [property: Description("Display name of the context.")] string Name,
    [property: Description("What the context is for.")] string Purpose,
    [property: Description("What the context covers; empty when none is recorded.")] string Scope,
    [property: Description("What the context leaves out; empty when none is recorded.")] string Exclusions,
    [property: Description("Free notes; empty when none are recorded.")] string Notes,
    [property: Description("Draft or Approved.")] string ReviewStatus,
    [property: Description("Current version. Pass it as expectedVersion to edit the context.")] long Version);

/// <summary>
/// Describes one modeled concept without exposing aggregate mutation.
/// </summary>
public sealed record ConceptDetail(
    [property: Description("Concept ID. Pass it as conceptId, sourceId or targetId to other Designer tools.")] string Id,
    [property: Description("ID of the context that owns the concept.")] string DomainId,
    [property: Description("Name of the concept.")] string Name,
    [property: Description("What the concept means in the business.")] string Definition,
    [property: Description("AggregateRoot, Entity or ValueObject; null when the concept is unclassified.")] string? Kind,
    [property: Description("Free notes; empty when none are recorded.")] string Notes,
    [property: Description("Draft or Approved.")] string ReviewStatus,
    [property: Description("Current version. Pass it as expectedVersion to edit the concept.")] long Version);

/// <summary>
/// Describes a concept field at its current edit version.
/// </summary>
public sealed record FieldDetail(
    [property: Description("Field ID. Pass it as fieldId to edit or remove the field.")] string Id,
    [property: Description("ID of the context that owns the field.")] string DomainId,
    [property: Description("ID of the concept that owns the field.")] string ConceptId,
    [property: Description("Name of the field.")] string Name,
    [property: Description("Data type of the field as authored.")] string DataType,
    [property: Description("True when every instance of the concept must have a value for this field.")] bool Required,
    [property: Description("Free notes; empty when none are recorded.")] string Notes,
    [property: Description("Current version. Pass it as expectedVersion to edit or remove the field.")] long Version);

/// <summary>
/// Identifies an authored link by its role on the source concept, at its current edit version.
/// </summary>
public sealed record RelationshipDetail(
    [property: Description("ID of the context that owns both concepts.")] string DomainId,
    [property: Description("ID of the concept that holds the role.")] string SourceId,
    [property: Description("Name of the role on the source concept; with sourceId it identifies the relationship.")] string Role,
    [property: Description("ID of the concept the role points to.")] string TargetId,
    [property: Description("Contains when the source owns the target, References when it only points to it.")] string Kind,
    [property: Description("Current version. Pass it as expectedVersion to replace or remove the relationship.")] long Version);

/// <summary>
/// Presents the committed definitions and relationships together.
/// </summary>
public sealed record DomainModel(
    [property: Description("The context definition.")] DomainDetail Domain,
    [property: Description("Every concept of the context.")] ConceptDetail[] Concepts,
    [property: Description("Every field of every concept of the context.")] FieldDetail[] Fields,
    [property: Description("Every relationship between concepts of the context.")] RelationshipDetail[] Relationships);
