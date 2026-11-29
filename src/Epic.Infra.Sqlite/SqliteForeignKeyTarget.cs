using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sqlite;

/// <summary>
/// Lets a deployment model reference another module's key without exposing its row type.
/// </summary>
public interface ISqliteForeignKeyTarget
{
    /// <summary>
    /// Adds a typed dependent foreign key and protects the principal from deletion.
    /// </summary>
    void Reference<TDependent>(EntityTypeBuilder<TDependent> dependent, Expression<Func<TDependent, object?>> foreignKey)
        where TDependent : class;
}

/// <summary>
/// Carries the owner-selected principal type behind its deployment contract.
/// </summary>
public sealed class SqliteForeignKeyTarget<TPrincipal> : ISqliteForeignKeyTarget where TPrincipal : class
{
    /// <inheritdoc />
    public void Reference<TDependent>(EntityTypeBuilder<TDependent> dependent, Expression<Func<TDependent, object?>> foreignKey)
        where TDependent : class =>
        dependent.HasOne<TPrincipal>().WithMany().HasForeignKey(foreignKey).OnDelete(DeleteBehavior.Restrict);
}
