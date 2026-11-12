using Epic.DomainDrivenDesign.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.DomainDrivenDesign.Data.Sql;

/// <summary>
/// Shares definition mappings with deployment without importing another module's model.
/// </summary>
public static class DomainDrivenDesignDataModel
{
    /// <summary>
    /// Keeps the existing definition tables and aggregate constraints in one mapping.
    /// </summary>
    public static void Configure(ModelBuilder model) => DefinitionSchema.Configure(model,
        typeof(ContextDefinition), typeof(ConceptDefinition), typeof(FieldDefinition), typeof(ConceptRelationship));
}
