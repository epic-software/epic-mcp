using Epic.Designer.Contracts;
using Epic.Mcp;

namespace Epic.Modules.Designer.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Designer.Contracts/Definitions.cs</c>.
/// </summary>
internal static class DefinitionsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (DomainInput value) => value.Name, "Display name of the context, at most 200 characters." },
        { (DomainInput value) => value.Purpose, "What the context is for, in plain words. Required." },
        { (DomainInput value) => value.Scope, "What the context covers. Null or empty for none." },
        { (DomainInput value) => value.Exclusions, "What the context deliberately leaves out. Null or empty for none." },
        { (DomainInput value) => value.Notes, "Free notes for readers. Null or empty for none." },
        { (DomainInput value) => value.ReviewStatus, "Draft while the definition is being worked on, Approved once it is agreed." },
        { (DomainInput value) => value.ExpectedVersion, "Version of the context as last read from designer_domain_list or designer_domain_read. Required when editing; omit when creating." },

        { (ConceptInput value) => value.Name, "Name of the concept, unique in its context regardless of letter case, at most 200 characters." },
        { (ConceptInput value) => value.Definition, "What the concept means in the business, in plain words. Required." },
        { (ConceptInput value) => value.Kind, "Classification of the concept: exactly AggregateRoot, Entity or ValueObject. Null leaves it unclassified; only a classified concept can contain others." },
        { (ConceptInput value) => value.Notes, "Free notes for readers. Null or empty for none." },
        { (ConceptInput value) => value.ReviewStatus, "Draft while the definition is being worked on, Approved once it is agreed." },
        { (ConceptInput value) => value.ExpectedVersion, "Version of the concept as last read from designer_domain_read. Required when editing; omit when creating." },

        { (FieldInput value) => value.Name, "Name of the field, unique in its concept regardless of letter case, at most 200 characters." },
        { (FieldInput value) => value.DataType, "Data type of the field as free text, such as string, decimal or Money, at most 120 characters." },
        { (FieldInput value) => value.Required, "True when every instance of the concept must have a value for this field. Always send true or false." },
        { (FieldInput value) => value.Notes, "Free notes for readers. Null or empty for none." },
        { (FieldInput value) => value.ExpectedVersion, "Version of the field as last read from designer_domain_read. Required when editing; omit when creating." },

        { (DomainDetail value) => value.Id, "Context ID. Pass it as domainId to other Designer tools." },
        { (DomainDetail value) => value.WorkspaceId, "ID of the workspace that owns the context." },
        { (DomainDetail value) => value.Name, "Display name of the context." },
        { (DomainDetail value) => value.Purpose, "What the context is for." },
        { (DomainDetail value) => value.Scope, "What the context covers; empty when none is recorded." },
        { (DomainDetail value) => value.Exclusions, "What the context leaves out; empty when none is recorded." },
        { (DomainDetail value) => value.Notes, "Free notes; empty when none are recorded." },
        { (DomainDetail value) => value.ReviewStatus, "Draft or Approved." },
        { (DomainDetail value) => value.Version, "Current version. Pass it as expectedVersion to edit the context." },

        { (ConceptDetail value) => value.Id, "Concept ID. Pass it as conceptId, sourceId or targetId to other Designer tools." },
        { (ConceptDetail value) => value.DomainId, "ID of the context that owns the concept." },
        { (ConceptDetail value) => value.Name, "Name of the concept." },
        { (ConceptDetail value) => value.Definition, "What the concept means in the business." },
        { (ConceptDetail value) => value.Kind, "AggregateRoot, Entity or ValueObject; null when the concept is unclassified." },
        { (ConceptDetail value) => value.Notes, "Free notes; empty when none are recorded." },
        { (ConceptDetail value) => value.ReviewStatus, "Draft or Approved." },
        { (ConceptDetail value) => value.Version, "Current version. Pass it as expectedVersion to edit the concept." },

        { (FieldDetail value) => value.Id, "Field ID. Pass it as fieldId to edit or remove the field." },
        { (FieldDetail value) => value.DomainId, "ID of the context that owns the field." },
        { (FieldDetail value) => value.ConceptId, "ID of the concept that owns the field." },
        { (FieldDetail value) => value.Name, "Name of the field." },
        { (FieldDetail value) => value.DataType, "Data type of the field as authored." },
        { (FieldDetail value) => value.Required, "True when every instance of the concept must have a value for this field." },
        { (FieldDetail value) => value.Notes, "Free notes; empty when none are recorded." },
        { (FieldDetail value) => value.Version, "Current version. Pass it as expectedVersion to edit or remove the field." },

        { (RelationshipDetail value) => value.DomainId, "ID of the context that owns both concepts." },
        { (RelationshipDetail value) => value.SourceId, "ID of the concept that holds the role." },
        { (RelationshipDetail value) => value.Role, "Name of the role on the source concept; with sourceId it identifies the relationship." },
        { (RelationshipDetail value) => value.TargetId, "ID of the concept the role points to." },
        { (RelationshipDetail value) => value.Kind, "Contains when the source owns the target, References when it only points to it." },
        { (RelationshipDetail value) => value.Version, "Current version. Pass it as expectedVersion to replace or remove the relationship." },

        { (DomainModel value) => value.Domain, "The context definition." },
        { (DomainModel value) => value.Concepts, "Every concept of the context." },
        { (DomainModel value) => value.Fields, "Every field of every concept of the context." },
        { (DomainModel value) => value.Relationships, "Every relationship between concepts of the context." }
    };
}
