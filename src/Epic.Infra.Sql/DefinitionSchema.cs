using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql;

/// <summary>
/// Keeps the authoritative schema independent of the module's private domain types.
/// </summary>
public static class DefinitionSchema
{
    /// <summary>
    /// Reuses the same table mappings for migrations and the module's private adapter.
    /// </summary>
    public static void Configure(ModelBuilder model, Type? contextType = null, Type? conceptType = null, Type? fieldType = null, Type? relationshipType = null)
    {
        const string prefix = "Epic.Labs.Workspace.Definitions.Domain.";
        EntityTypeBuilder Entity(Type? type, string name) => type is null ? model.Entity(prefix + name) : model.Entity(type);
        var context = Entity(contextType, "ContextDefinition");
        var concept = Entity(conceptType, "ConceptDefinition");
        var field = Entity(fieldType, "FieldDefinition");
        var relationship = Entity(relationshipType, "ConceptRelationship");

        context.ToTable("BoundedContexts", table =>
        {
            table.HasCheckConstraint("CK_BoundedContexts_Name", "length(trim(Name)) > 0");
            table.HasCheckConstraint("CK_BoundedContexts_Purpose", "length(trim(Purpose)) > 0");
            table.HasCheckConstraint("CK_BoundedContexts_ReviewStatus", "ReviewStatus IN ('Draft', 'Approved')");
        });
        context.Property<string>("Id").HasColumnName("ContextId");
        context.HasKey("Id");
        Text(context, "Name", "Purpose", "Scope", "Exclusions", "Notes", "ReviewStatus");
        Version(context);

        concept.ToTable("Concepts", table =>
        {
            table.HasCheckConstraint("CK_Concepts_Text", "length(trim(Name)) > 0 AND length(trim(Definition)) > 0");
            table.HasCheckConstraint("CK_Concepts_Kind", "Kind IN ('AggregateRoot', 'Entity', 'ValueObject')");
            table.HasCheckConstraint("CK_Concepts_ReviewStatus", "ReviewStatus IN ('Draft', 'Approved')");
        });
        concept.Property<string>("Id").HasColumnName("ConceptId");
        concept.HasKey("Id");
        Text(concept, "ContextId", "Name", "Definition", "Notes", "ReviewStatus");
        concept.Property<string>("Kind").IsRequired(false);
        Version(concept);
        concept.HasAlternateKey("ContextId", "Id");
        concept.HasOne(context.Metadata.Name, null).WithMany().HasForeignKey("ContextId").OnDelete(DeleteBehavior.Restrict);
        concept.Property<string>("Name").UseCollation("NOCASE");
        concept.HasIndex("ContextId", "Name").IsUnique();

        field.ToTable("ConceptFields", table =>
        {
            table.HasCheckConstraint("CK_ConceptFields_Name", "length(trim(Name)) BETWEEN 1 AND 200");
            table.HasCheckConstraint("CK_ConceptFields_DataType", "length(trim(DataType)) BETWEEN 1 AND 120");
            table.HasCheckConstraint("CK_ConceptFields_Required", "Required IN (0, 1)");
        });
        field.Property<string>("Id").HasColumnName("FieldId");
        field.HasKey("Id");
        Text(field, "ContextId", "ConceptId", "Name", "DataType", "Notes");
        field.Property<bool>("Required");
        Version(field);
        field.HasOne(concept.Metadata.Name, null).WithMany().HasForeignKey("ContextId", "ConceptId")
            .HasPrincipalKey("ContextId", "Id").OnDelete(DeleteBehavior.Cascade);
        field.Property<string>("Name").UseCollation("NOCASE");
        field.HasIndex("ContextId", "ConceptId", "Name").IsUnique();

        relationship.ToTable("ConceptRelationships", table =>
        {
            table.HasCheckConstraint("CK_ConceptRelationships_Role", "length(trim(Role)) BETWEEN 1 AND 120");
            table.HasCheckConstraint("CK_ConceptRelationships_Kind", "Kind IN ('Contains', 'References')");
            table.HasCheckConstraint("CK_ConceptRelationships_Containment", "Kind = 'References' OR SourceId <> TargetId");
        });
        Text(relationship, "ContextId", "SourceId", "Role", "TargetId", "Kind");
        relationship.HasKey("ContextId", "SourceId", "Role");
        relationship.HasOne(concept.Metadata.Name, null).WithMany().HasForeignKey("ContextId", "SourceId")
            .HasPrincipalKey("ContextId", "Id").OnDelete(DeleteBehavior.Restrict);
        relationship.HasOne(concept.Metadata.Name, null).WithMany().HasForeignKey("ContextId", "TargetId")
            .HasPrincipalKey("ContextId", "Id").OnDelete(DeleteBehavior.Restrict);
    }

    private static void Text(EntityTypeBuilder builder, params string[] names)
    {
        foreach (var name in names) builder.Property<string>(name).IsRequired();
    }

    private static void Version(EntityTypeBuilder builder) => builder.Property<long>("Version").HasDefaultValue(0L).IsConcurrencyToken();
}
