using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Workspace;

/// <summary>Applies Workspace edits atomically inside the selected bounded context.</summary>
internal sealed class WorkspaceModelService(IDbContextFactory<WorkspaceDbContext> factory)
{
    /// <summary>Loads one snapshot even when another client is editing the model.</summary>
    internal WorkspaceSnapshot Read(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var db = factory.CreateDbContext();
        using var transaction = ((SqliteConnection)db.Database.GetDbConnection()).OpenDeferred();
        db.Database.UseTransaction(transaction);
        var snapshot = new WorkspaceSnapshot(
            db.Set<Context>().AsNoTracking().OrderBy(row => EF.Functions.Collate(row.Name, "NOCASE")).ToArray(),
            db.Set<Concept>().AsNoTracking().OrderBy(row => row.Name).ToArray(),
            db.Set<Relationship>().AsNoTracking().OrderBy(row => row.SourceId).ThenBy(row => row.Role).ToArray(),
            db.Set<Field>().AsNoTracking().OrderBy(row => row.Name).ToArray());
        transaction.Commit();
        return snapshot;
    }

    /// <summary>Creates a context or updates its description without changing identity.</summary>
    internal Context SaveContext(ContextInput input, string? id, CancellationToken cancellationToken) => Write(db =>
    {
        var row = new Context(id ?? $"CTX-{Guid.NewGuid()}", WorkspaceRules.Text(input.Name, "Name", 200, true),
            WorkspaceRules.Text(input.Purpose, "Purpose", required: true), WorkspaceRules.Text(input.Scope, "Scope"),
            WorkspaceRules.Text(input.Exclusions, "Exclusions"), WorkspaceRules.Text(input.Notes, "Notes"), WorkspaceRules.Status(input.ReviewStatus));
        return Save(db, row, id is null ? null : RequireContext(db, id));
    }, cancellationToken);

    /// <summary>Preserves all existing link invariants when classification changes.</summary>
    internal Concept SaveConcept(string contextId, ConceptInput input, string? id, CancellationToken cancellationToken) => Write(db =>
    {
        RequireContext(db, contextId);
        var row = NewConcept(contextId, input, id);
        var previous = id is null ? null : RequireConcept(db, contextId, id);
        if (previous is not null && previous.Kind != row.Kind)
        {
            var links = Links(db, contextId);
            if (previous.Kind == "AggregateRoot" && links.Any(edge => edge.SourceId == id && edge.Kind == "Contains"))
                throw new WorkspaceModelException("Reassign owned members before changing an aggregate root classification.");
            var concepts = db.Set<Concept>().Where(item => item.ContextId == contextId).ToDictionary(item => item.Id);
            concepts[row.Id] = row;
            foreach (var edge in links.Where(edge => edge.SourceId == id || edge.TargetId == id))
                WorkspaceRules.Validate(edge, concepts[edge.SourceId], concepts[edge.TargetId], links);
        }
        return Save(db, row, previous);
    }, cancellationToken);

    /// <summary>Commits the new definition and its containment as one operation.</summary>
    internal MemberResult CreateMember(string contextId, string sourceId, ConceptInput input, string role, CancellationToken cancellationToken) => Write(db =>
    {
        var source = RequireConcept(db, contextId, sourceId);
        var member = NewConcept(contextId, input, null);
        var edge = new Relationship(contextId, sourceId, WorkspaceRules.Text(role, "Role", 120, true), member.Id, "Contains");
        var links = Links(db, contextId);
        if (links.Any(item => item.SourceId == sourceId && item.Role == edge.Role))
            throw new WorkspaceModelException("This role is already linked. Edit the existing relationship instead.");
        WorkspaceRules.Validate(edge, source, member, links);
        db.Add(member);
        db.Add(edge);
        return new MemberResult(member, links.Where(item => item.SourceId == sourceId).Append(edge).OrderBy(item => item.Role, StringComparer.Ordinal).ToArray());
    }, cancellationToken);

    /// <summary>Replaces the link at an existing role or creates it if absent.</summary>
    internal Relationship SaveRelationship(string contextId, string sourceId, RelationshipInput input, CancellationToken cancellationToken) => Write(db =>
    {
        var source = RequireConcept(db, contextId, sourceId);
        var target = RequireConcept(db, contextId, WorkspaceRules.Text(input.TargetId, "Target", required: true));
        var edge = new Relationship(contextId, sourceId, WorkspaceRules.Text(input.Role, "Role", 120, true), target.Id, input.Kind ?? "");
        var links = Links(db, contextId);
        WorkspaceRules.Validate(edge, source, target, links);
        return Save(db, edge, links.SingleOrDefault(item => item.SourceId == sourceId && item.Role == edge.Role));
    }, cancellationToken);

    /// <summary>Removes a link while retaining both definitions.</summary>
    internal void RemoveRelationship(string contextId, string sourceId, string role, CancellationToken cancellationToken) => Write(db =>
    {
        db.Remove(db.Set<Relationship>().Find(contextId, sourceId, role) ?? throw new WorkspaceModelException("Relationship not found."));
        return true;
    }, cancellationToken);

    /// <summary>Writes a field only within its owning definition.</summary>
    internal Field SaveField(string contextId, string conceptId, FieldInput input, string? id, CancellationToken cancellationToken) => Write(db =>
    {
        RequireConcept(db, contextId, conceptId);
        var row = new Field(id ?? $"FIELD-{Guid.NewGuid()}", contextId, conceptId, WorkspaceRules.Text(input.Name, "Name", 200, true),
            WorkspaceRules.Text(input.DataType, "Data type", 120, true), input.Required ?? throw new WorkspaceModelException("Required must be true or false."),
            WorkspaceRules.Text(input.Notes, "Notes"));
        return Save(db, row, id is null ? null : RequireField(db, contextId, conceptId, id));
    }, cancellationToken);

    /// <summary>Removes a field only from the requested definition.</summary>
    internal void RemoveField(string contextId, string conceptId, string id, CancellationToken cancellationToken) => Write(db =>
    {
        db.Remove(RequireField(db, contextId, conceptId, id));
        return true;
    }, cancellationToken);

    private T Write<T>(Func<WorkspaceDbContext, T> edit, CancellationToken cancellationToken)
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
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            throw new WorkspaceModelException("This name is already in use in the selected scope.");
        }
    }

    private static T Save<T>(WorkspaceDbContext db, T row, T? previous) where T : class
    {
        if (previous is null) db.Add(row);
        else db.Entry(previous).CurrentValues.SetValues(row);
        return row;
    }

    private static Context RequireContext(WorkspaceDbContext db, string id) =>
        db.Set<Context>().Find(id) ?? throw new WorkspaceModelException("Bounded context not found.");

    private static Concept RequireConcept(WorkspaceDbContext db, string contextId, string id) =>
        db.Set<Concept>().SingleOrDefault(item => item.Id == id && item.ContextId == contextId)
        ?? throw new WorkspaceModelException("Concept not found in this bounded context.");

    private static Field RequireField(WorkspaceDbContext db, string contextId, string conceptId, string id) =>
        db.Set<Field>().SingleOrDefault(item => item.Id == id && item.ContextId == contextId && item.ConceptId == conceptId)
        ?? throw new WorkspaceModelException("Field not found in this definition.");

    private static Relationship[] Links(WorkspaceDbContext db, string contextId) =>
        db.Set<Relationship>().Where(edge => edge.ContextId == contextId).ToArray();

    private static Concept NewConcept(string contextId, ConceptInput input, string? id) =>
        new(id ?? $"CON-{Guid.NewGuid()}", contextId, WorkspaceRules.Text(input.Name, "Name", 200, true),
            WorkspaceRules.Text(input.Definition, "Definition", required: true), WorkspaceRules.Kind(input.Kind),
            WorkspaceRules.Text(input.Notes, "Notes"), WorkspaceRules.Status(input.ReviewStatus));
}

/// <summary>Uses a deferred SQLite transaction so readers do not take a writer lock.</summary>
internal static class WorkspaceReadTransaction
{
    /// <summary>Opens a transaction that acquires its snapshot at the first query.</summary>
    internal static SqliteTransaction OpenDeferred(this SqliteConnection connection)
    {
        connection.Open();
        return connection.BeginTransaction(deferred: true);
    }
}
