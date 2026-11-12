using Epic.DomainDrivenDesign.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.DomainDrivenDesign.Data.Sql;

/// <summary>
/// Keeps EF tracking, SQLite transactions and provider errors outside model use cases.
/// </summary>
/// <remarks>
/// Each operation creates and disposes its own context. Reads use one snapshot across all four
/// definition tables. Writes save the complete edited aggregate in one transaction. Cancellation is
/// checked before work and before saving writes; synchronous EF queries are not interrupted mid-query.
/// Version conflicts and unique-name violations become <see cref="DefinitionEditException"/>.
/// </remarks>
internal sealed class SqliteDefinitionStorageService(IDbContextFactory<DomainDrivenDesignDbContext> factory) : IDefinitionStorageService
{
    /// <inheritdoc/>
    public DefinitionSnapshot Read(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var db = factory.CreateDbContext();
        db.Database.OpenConnection();
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
        db.Database.UseTransaction(transaction);
        var snapshot = new DefinitionSnapshot(
            db.Set<ContextDefinition>().AsNoTracking().OrderBy(row => EF.Functions.Collate(row.Name, "NOCASE")).ToArray(),
            db.Set<ConceptDefinition>().AsNoTracking().OrderBy(row => row.Name).ToArray(),
            db.Set<ConceptRelationship>().AsNoTracking().OrderBy(row => row.SourceId).ThenBy(row => row.Role).ToArray(),
            db.Set<FieldDefinition>().AsNoTracking().OrderBy(row => row.Name).ToArray());
        transaction.Commit();
        return snapshot;
    }

    /// <inheritdoc/>
    public ContextDefinition Add(ContextDefinition context, CancellationToken cancellationToken) => Write(db => { db.Add(context); return context; }, cancellationToken);

    /// <inheritdoc/>
    public T Edit<T>(string contextId, Func<BoundedContext, T> edit, CancellationToken cancellationToken) => Write(db =>
    {
        var context = db.Set<ContextDefinition>().Find(contextId) ?? throw new DefinitionEditException("Bounded context not found.");
        var concepts = db.Set<ConceptDefinition>().Where(item => item.ContextId == contextId).ToArray();
        var fields = db.Set<FieldDefinition>().Where(item => item.ContextId == contextId).ToArray();
        var relationships = db.Set<ConceptRelationship>().Where(item => item.ContextId == contextId).ToArray();
        var aggregate = BoundedContext.Restore(context, concepts, fields, relationships);
        var result = edit(aggregate);
        db.Entry(context).CurrentValues.SetValues(aggregate.Definition);
        Synchronize(db, concepts, aggregate.Concepts, item => item.Id);
        Synchronize(db, fields, aggregate.Fields, item => item.Id);
        Synchronize(db, relationships, aggregate.Relationships, item => (item.SourceId, item.Role));
        return result;
    }, cancellationToken);

    private T Write<T>(Func<DomainDrivenDesignDbContext, T> edit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        try
        {
            var result = edit(db);
            cancellationToken.ThrowIfCancellationRequested();
            db.SaveChanges();
            transaction.Commit();
            return result;
        }
        catch (DbUpdateConcurrencyException error)
        {
            throw new DefinitionEditException("This item changed. Reload it before editing.", error);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            throw new DefinitionEditException("This name is already in use in the selected scope.", error);
        }
    }

    private static void Synchronize<T, TKey>(DomainDrivenDesignDbContext db, IEnumerable<T> previous, IEnumerable<T> current, Func<T, TKey> key)
        where T : class where TKey : notnull
    {
        var retained = previous.ToDictionary(key);
        foreach (var row in current)
        {
            if (retained.Remove(key(row), out var existing)) db.Entry(existing).CurrentValues.SetValues(row);
            else db.Add(row);
        }
        db.RemoveRange(retained.Values);
    }
}
