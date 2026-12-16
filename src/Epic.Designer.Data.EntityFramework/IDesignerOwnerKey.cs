using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Designer.Data.EntityFramework;

/// <summary>
/// Adds the foreign key from a Designer row to the row of its owner, a workspace or a provider connection, whose type
/// only the model of the deployment knows.
/// </summary>
/// <remarks>See <see cref="DesignerStorageModel.ConfigureOwnership"/>.</remarks>
public interface IDesignerOwnerKey
{
    /// <summary>
    /// Adds the foreign key, and keeps the owner from being deleted while a row refers to it.
    /// </summary>
    /// <typeparam name="TDependent">The row that refers to its owner.</typeparam>
    /// <param name="dependent">The builder of the row.</param>
    /// <param name="foreignKey">The property that holds the ID of the owner.</param>
    void Reference<TDependent>(EntityTypeBuilder<TDependent> dependent, Expression<Func<TDependent, object?>> foreignKey)
        where TDependent : class;
}
