using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "module-data-sql")]
public sealed class IndexQueryTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(25)]
    public async Task EditDossier_BatchesPinnedPagesAndStatementsAndUsesTheirIdentityIndexes(int count)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "queries", "Queries");
        }
        var store = new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path));
        store.CreateIndex(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
        DossierStatementDraft[] statements = Enumerable.Range(0, count).Select(number => new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim " + number, [])).ToArray();
        DossierLinkDraft[] links = statements.Select((statement, number) => new DossierLinkDraft(new(Guid.NewGuid(), "Page " + number, "", [new(statement.RevisionId, 0)]))).ToArray();
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
            new(Guid.NewGuid(), "Main", "Main body"), links, [], statements);
        new IndexDossiers(store).SaveDossier(workspace, "research", draft, CancellationToken.None);

        using var commands = new Commands(path);
        DossierDraft edited = store.EditDossier(workspace, "research", draft.DossierId);
        Assert.Equal(count, edited.Subpages.Length);
        Assert.Equal(statements.Select(statement => statement.RevisionId), edited.Statements!.Select(statement => statement.RevisionId));
        // One round trip each for the workspace, the revision, the main page, the subpages, the sources and the statements.
        Assert.Equal(6, commands.Executed.Count);
        Assert.Single(commands.Executed, command => command.Sql.Contains("FROM \"Workspaces\"", StringComparison.Ordinal));
        CapturedCommand statementRead = Assert.Single(commands.Executed, command => command.Sql.Contains("FROM \"IndexStatementRevisions\"", StringComparison.Ordinal));
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadOnly));
        connection.Open();
        using SqliteCommand explain = connection.CreateCommand();
        explain.CommandText = "EXPLAIN QUERY PLAN " + statementRead.Sql;
        foreach ((string? name, object? value) in statementRead.Parameters)
        {
            explain.Parameters.AddWithValue(name, value);
        }

        using SqliteDataReader reader = explain.ExecuteReader();
        var plan = new List<string>();
        while (reader.Read())
        {
            plan.Add(reader.GetString(3));
        }

        Assert.Contains(plan, step => step.Contains("SEARCH", StringComparison.Ordinal) && step.Contains("IndexStatementRevisions", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReadDossier_FlagsSubpagesWithContentAndTreatsWhitespaceAsEmpty()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var workspace = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "outline", "Outline");
        }
        var store = new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path));
        store.CreateIndex(new KnowledgeIndex(workspace, "research", "Research", ""), CancellationToken.None);
        var claim = new DossierStatementDraft(Guid.NewGuid(), Guid.NewGuid(), "Claim", []);
        DossierLinkDraft[] links =
        [
            new(new(Guid.NewGuid(), "Written", "Body")),
            new(new(Guid.NewGuid(), "Empty", "")),
            new(new(Guid.NewGuid(), "Blank", " \t\r\n")),
            new(new(Guid.NewGuid(), "Claim only", "", [new(claim.RevisionId, 0)]))
        ];
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "Description", "Summary",
            new(Guid.NewGuid(), "Main", "Main body"), links, [], [claim]);
        new IndexDossiers(store).SaveDossier(workspace, "research", draft, CancellationToken.None);

        DossierOutline outline = store.ReadDossier(workspace, "research", draft.DossierId, null);

        Assert.Equal(new[] { "Written", "Empty", "Blank", "Claim only" }, outline.Subpages.Select(link => link.Title));
        Assert.Equal(new[] { true, false, false, true }, outline.Subpages.Select(link => link.HasContent));
    }

    [Fact]
    public async Task Catalog_OpenCallerTransaction_PreservesCallerConnectionAndTransaction()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(path));
        connection.Open();
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
        var store = new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path));
        Assert.Empty(store.Catalog().Indexes);

        Assert.Equal(ConnectionState.Open, connection.State);
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1";
        Assert.Equal(1L, command.ExecuteScalar());
        transaction.Rollback();
    }

    private sealed record CapturedCommand(string Sql, (string Name, object Value)[] Parameters);

    private sealed class Commands : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string _path;
        private readonly IDisposable _subscription;
        private readonly List<IDisposable> _listeners = [];
        internal ConcurrentQueue<CapturedCommand> Executed { get; } = new();
        internal Commands(string path)
        {
            this._path = path;
            _subscription = DiagnosticListener.AllListeners.Subscribe(this);
        }
        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
            {
                _listeners.Add(value.Subscribe(this));
            }
        }
        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key == RelationalEventId.CommandExecuted.Name && value.Value is CommandExecutedEventData data
                && data.Command.Connection?.DataSource == _path)
            {
                Executed.Enqueue(new(data.Command.CommandText, data.Command.Parameters.Cast<SqliteParameter>().Select(parameter => (parameter.ParameterName, parameter.Value!)).ToArray()));
            }
        }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void Dispose()
        {
            _subscription.Dispose();
            foreach (IDisposable listener in _listeners)
            {
                listener.Dispose();
            }
        }
    }
}
