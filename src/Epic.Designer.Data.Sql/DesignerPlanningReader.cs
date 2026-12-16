using System.Data.Common;
using Epic.Designer.Contracts;
using Epic.Designer.Data.EntityFramework.Sessions;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Reads the Designer projection on the plan's connection. A separate read lease could see a newer wording version.
/// </summary>
/// <remarks>
/// The plan lends its transaction to a synchronous read, and SQLite runs its commands synchronously. So the read runs
/// in <see cref="DesignerPlanningSession"/>, without awaits.
/// </remarks>
internal sealed class DesignerPlanningReader(IDbContextFactory<DesignerDbContext> factory, bool scenariosEnabled)
{
    /// <summary>
    /// Borrows the active transaction without taking ownership of its lifetime or loading scenario narratives.
    /// </summary>
    internal PlanningCatalogue Read(DbTransaction transaction, PlanningQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using DesignerDbContext db = factory.CreateDbContext();
        db.Database.SetDbConnection(transaction.Connection!, contextOwnsConnection: false);
        db.Database.UseTransaction(transaction);
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        return new DesignerPlanningSession(db).Read(query, scenariosEnabled, cancellationToken);
    }
}
