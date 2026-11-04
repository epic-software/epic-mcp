using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Workspace;

/// <summary>Maps the Workspace tables without taking ownership of the Findings schema.</summary>
internal sealed class WorkspaceDbContext(DbContextOptions<WorkspaceDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Context>().ToTable("bounded_context").HasKey(row => row.Id);
        var concept = model.Entity<Concept>().ToTable("concept");
        concept.HasKey(row => row.Id);
        concept.HasAlternateKey(row => new { row.ContextId, row.Id });
        concept.HasOne<Context>().WithMany().HasForeignKey(row => row.ContextId).OnDelete(DeleteBehavior.Restrict);
        concept.Property(row => row.Name).UseCollation("NOCASE");

        var link = model.Entity<Relationship>().ToTable("concept_relationship");
        link.HasKey(row => new { row.ContextId, row.SourceId, row.Role });
        link.HasOne<Concept>().WithMany().HasForeignKey(row => new { row.ContextId, row.SourceId })
            .HasPrincipalKey(row => new { row.ContextId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        link.HasOne<Concept>().WithMany().HasForeignKey(row => new { row.ContextId, row.TargetId })
            .HasPrincipalKey(row => new { row.ContextId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var field = model.Entity<Field>().ToTable("concept_field");
        field.HasKey(row => row.Id);
        field.HasOne<Concept>().WithMany().HasForeignKey(row => new { row.ContextId, row.ConceptId })
            .HasPrincipalKey(row => new { row.ContextId, row.Id }).OnDelete(DeleteBehavior.Cascade);
        field.Property(row => row.Name).UseCollation("NOCASE");

        foreach (var property in model.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()))
            property.SetColumnName(Regex.Replace(property.Name, "(?<!^)[A-Z]", "_$0").ToLowerInvariant());
    }
}
