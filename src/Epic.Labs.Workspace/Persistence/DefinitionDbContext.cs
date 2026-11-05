using Epic.Infra.Sql;
using Epic.Labs.Workspace.Definitions.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Workspace.Persistence;

/// <summary>
/// Tracks private definition types against the shared authoritative table schema.
/// </summary>
internal sealed class DefinitionDbContext(DbContextOptions<DefinitionDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model) =>
        DefinitionSchema.Configure(model, typeof(ContextDefinition), typeof(ConceptDefinition), typeof(FieldDefinition), typeof(ConceptRelationship));
}
