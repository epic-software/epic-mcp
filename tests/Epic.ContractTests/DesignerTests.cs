using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Database.Migrations.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql;
using Epic.Designer.Domain;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Designer;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the Designer application and deployment schema through their public ports.
/// </summary>
public sealed class DesignerTests
{
    private static readonly Guid s_workspace = new("10000000-0000-0000-0000-000000000010");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Preserves the previous module's domain and concept ownership rules through the new application boundary.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DomainAggregate_PersistsOwnedDefinitions()
    {
        await using Fixture app = await Fixture.CreateAsync(restrictWorkspace: false);
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        ConceptDetail root = app.Definitions.SaveConcept(s_workspace, domain, null, new("Order", "Order placed by a client.", "AggregateRoot", null, "Draft"), Cancellation);
        ConceptDetail member = app.Definitions.CreateMember(s_workspace, domain, root.Id, " quote ", new("Quote", "The order's price.", "ValueObject", null, "Draft"), Cancellation);
        FieldDetail field = app.Definitions.SaveField(s_workspace, domain, member.Id, null, new("Amount", "decimal", true, null), Cancellation);
        Assert.Throws<DesignerValidationException>(() => app.Definitions.SaveConcept(s_workspace, domain, null,
            new("Widget\0A", "Invalid concept name.", "ValueObject", null, "Draft"), Cancellation));
        Assert.Throws<DesignerValidationException>(() => app.Definitions.SaveField(s_workspace, domain, member.Id, null,
            new("Widget\0B", "decimal", true, null), Cancellation));
        DomainModel model = app.Definitions.ReadDomain(s_workspace, domain, Cancellation);
        Assert.Equal(s_workspace, model.Domain.WorkspaceId);
        Assert.Equal(domain, Assert.Single(app.Definitions.ListDomains(s_workspace, Cancellation)).Id);

        Guid otherWorkspace = app.RegisterWorkspace();
        Assert.Empty(app.Definitions.ListDomains(otherWorkspace, Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Definitions.SaveDomain(Guid.Empty, null, DomainInput(), Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Definitions.ReadDomain(otherWorkspace, domain, Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Definitions.SaveDomain(otherWorkspace, domain, DomainInput(), Cancellation));
        Assert.Equal(root.Id, Assert.Single(model.Relationships).SourceId);
        Assert.Equal(member.Id, model.Relationships[0].TargetId);
        Assert.Equal(field, Assert.Single(model.Fields));
        RelationshipDetail quote = model.Relationships[0];
        Assert.Equal("quote", quote.Role);
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveRelationship(s_workspace, domain, root.Id, "quote", root.Id,
            "References", null, Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Definitions.RemoveRelationship(s_workspace, domain, root.Id, " quote ",
            quote.Version + 1, Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Definitions.RemoveField(s_workspace, domain, member.Id, field.Id,
            field.Version + 1, Cancellation));
        Assert.Equal(model.Relationships, app.Definitions.ReadDomain(s_workspace, domain, Cancellation).Relationships);
        RelationshipDetail replaced = app.Definitions.SaveRelationship(s_workspace, domain, root.Id, " quote ", member.Id, "References",
            quote.Version, Cancellation);
        Assert.Equal(quote.Version + 1, replaced.Version);
        ConceptDetail reclassified = app.Definitions.SaveConcept(s_workspace, domain, member.Id,
            new("Quote", "The order's price.", null, null, "Draft", member.Version), Cancellation);
        Assert.Null(reclassified.Kind);
        Assert.Equal(replaced, Assert.Single(app.Definitions.ReadDomain(s_workspace, domain, Cancellation).Relationships));
        app.Definitions.RemoveField(s_workspace, domain, member.Id, field.Id, field.Version, Cancellation);
        app.Definitions.RemoveRelationship(s_workspace, domain, root.Id, " quote ", replaced.Version, Cancellation);
        DomainModel updated = app.Definitions.ReadDomain(s_workspace, domain, Cancellation);
        Assert.Empty(updated.Fields);
        Assert.Empty(updated.Relationships);
        Assert.Equal(2, updated.Concepts.Length);
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveRelationship(s_workspace, domain, root.Id, "quote",
            member.Id, "References", replaced.Version, Cancellation));
        RelationshipDetail recreated = app.Definitions.SaveRelationship(s_workspace, domain, root.Id, "quote",
            member.Id, "References", null, Cancellation);
        Assert.True(recreated.Version > replaced.Version);
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveRelationship(s_workspace, domain, root.Id, "quote",
            member.Id, "References", replaced.Version, Cancellation));
        Assert.Equal(recreated, Assert.Single(app.Definitions.ReadDomain(s_workspace, domain, Cancellation).Relationships));
    }

    /// <summary>
    /// Rejects an edit of an earlier version as a conflict and reads the aggregate once for an edit.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DefinitionEdit_RejectsAStaleVersionAndReadsTheAggregateOnce()
    {
        await using Fixture app = await Fixture.CreateAsync();
        DomainDetail domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation);
        ConceptDetail order = app.Definitions.SaveConcept(s_workspace, domain.Id, null,
            new("Order", "Order placed by a client.", "AggregateRoot", null, "Draft"), Cancellation);
        FieldDetail total = app.Definitions.SaveField(s_workspace, domain.Id, order.Id, null, new("Total", "decimal", true, null), Cancellation);
        FieldDetail note = app.Definitions.SaveField(s_workspace, domain.Id, order.Id, null, new("Note", "string", false, null), Cancellation);
        Assert.False(JsonSerializer.Deserialize<FieldInput>("""{"name":"Note","dataType":"string","required":false}""", ModuleContract.Json)!.Required);
        JsonException missing = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FieldInput>(
            """{"name":"Note","dataType":"string"}""", ModuleContract.Json));
        Assert.Contains("required", missing.Message, StringComparison.Ordinal);

        app.Queries.Clear();
        FieldDetail edited = app.Definitions.SaveField(s_workspace, domain.Id, order.Id, total.Id,
            new("Total", "money", true, null, total.Version), Cancellation);
        Assert.Equal(total.Version + 1, edited.Version);
        Assert.Single(app.Queries.Predicates("DesignerFields"));
        Assert.Single(app.Queries.Predicates("DesignerConceptRelationships"));

        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveField(s_workspace, domain.Id, order.Id, total.Id,
            new("Total", "decimal", true, null, total.Version), Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveConcept(s_workspace, domain.Id, order.Id,
            new("Order", "A stale edit.", "AggregateRoot", null, "Draft", order.Version + 1), Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveDomain(s_workspace, domain.Id,
            DomainInput() with { ExpectedVersion = domain.Version + 1 }, Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Definitions.SaveField(s_workspace, domain.Id, order.Id, "FIELD-unknown",
            new("Other", "string", false, null, 0), Cancellation));

        app.Definitions.RemoveField(s_workspace, domain.Id, order.Id, note.Id, note.Version, Cancellation);
        DomainModel model = app.Definitions.ReadDomain(s_workspace, domain.Id, Cancellation);
        Assert.Equal("money", Assert.Single(model.Fields).DataType);
    }

    /// <summary>
    /// Identifies a missing concept when the MCP caller supplies an explicit null source.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-domain-definitions")]
    public async Task MemberCreate_RejectsAnExplicitlyNullSource()
    {
        await using Fixture app = await Fixture.CreateAsync();
        DomainDetail domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation);

        CallToolResult result = await RegisteredTools.InvokeAsync(new DesignerModule(), services =>
        {
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
            services.AddSingleton(app.Definitions);
            services.AddSingleton(app.Catalog);
        }, "designer_member_create", new
        {
            workspaceId = s_workspace,
            domainId = domain.Id,
            sourceId = (string?)null,
            role = "lines",
            input = new ConceptInput("Line", "One ordered product.", "Entity", null, "Draft")
        }, Cancellation);

        Assert.True(result.IsError);
        Assert.Equal("Concept not found in this domain.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal("Rejected", result.StructuredContent!.Value.GetProperty("writeOutcome").GetString());
        Assert.Empty(app.Definitions.ReadDomain(s_workspace, domain.Id, Cancellation).Concepts);
    }

    /// <summary>
    /// Gives clients a confirmation hint for every Designer tool that can replace or remove retained data.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-tool-annotations")]
    public void DefinitionTools_AdvertiseWhichOperationsCanDestroyRetainedData()
    {
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        new DesignerModule().ConfigureMcp(registrations.AddMcpServer());
        using ServiceProvider services = registrations.BuildServiceProvider();
        McpServerOptions options = services.GetRequiredService<IOptions<McpServerOptions>>().Value;

        string[] destructive = options.ToolCollection!.Select(tool => tool.ProtocolTool)
            .Where(tool => tool.Annotations?.DestructiveHint == true).Select(tool => tool.Name)
            .Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["designer_concept_save", "designer_domain_save", "designer_field_remove", "designer_field_save",
            "designer_relationship_remove", "designer_relationship_save"], destructive);
    }

    /// <summary>
    /// Gives both discovery operations the same rejected outcome when the Workspace database cannot be read.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-workspace-discovery")]
    public async Task Discovery_ReportsUnavailableWorkspaceStorage()
    {
        using var directory = new TemporaryDirectory();
        string databasePath = Path.Combine(directory.Path, "unavailable.db");

        CallToolResult[] failures =
        [
            await Call("designer_workspace_list", new { }),
            await Call("designer_domain_list", new { workspaceId = s_workspace })
        ];
        Assert.All(failures, result =>
        {
            Assert.True(result.IsError);
            Assert.Equal("MOD101: Workspace storage is temporarily unavailable.",
                Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
            Assert.Equal("Rejected", result.StructuredContent!.Value.GetProperty("writeOutcome").GetString());
        });

        Task<CallToolResult> Call(string name, object arguments) =>
            RegisteredTools.InvokeAsync(new DesignerModule(), services =>
            {
                services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
                services.AddWorkspacePersistence(databasePath, WorkspaceAccess.Only(s_workspace));
                DesignerModule.ConfigureServices(services, databasePath);
            }, name, arguments, Cancellation);
    }

    /// <summary>
    /// Proves key composition survives a Workspace table rename without exposing either module's rows.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-typed-deployment")]
    public void DeploymentOwnership_SurvivesAWorkspaceTableRename()
    {
        var model = new ModelBuilder();
        WorkspaceDataModel.Configure(model);
        DesignerDataModel.Configure(model);
        IMutableEntityType workspace = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == "Workspaces");
        workspace.SetTableName("InstallationWorkspaces");

        DesignerDataModel.ConfigureOwnership(model, WorkspaceDataModel.WorkspaceKey, WorkspaceDataModel.ProviderConnectionKey);

        IMutableEntityType domain = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == "DesignerDomains");
        Assert.Contains(domain.GetForeignKeys(), key => key.PrincipalEntityType == workspace
            && key.Properties.Single().Name == "WorkspaceId" && key.DeleteBehavior == DeleteBehavior.Restrict);
        foreach (string table in new[] { "DesignerProcessFlows", "DesignerScenarios" })
        {
            IMutableEntityType workflow = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == table);
            Assert.Contains(workflow.GetForeignKeys(), key => key.PrincipalEntityType == domain
                && key.Properties.Select(property => property.Name).SequenceEqual(["WorkspaceId", "DomainId"]));
        }
    }

    /// <summary>
    /// Verifies the placement upgrade preserves existing scenario rows and gives unnamed sections the order used by authoring.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-placement-upgrade")]
    public async Task PlacementUpgrade_PreservesExistingColumnsAndUsesAuthoringOrder()
    {
        const string previousMigration = "20261129120347_CreateDesignerSchema";
        const string named = """{"Placement":{"Section":"Orders","Group":" Intake ","SectionOrder":1,"Position":2,"IsGroupOverview":true}}""";
        const string unnamed = """{"Placement":{"Group":"Intake","Position":5,"IsGroupOverview":true}}""";
        const string empty = """{"Placement":{"Section":"","SectionOrder":2,"Position":6}}""";
        const string duplicate = """{"Placement":{"Section":" Orders ","Group":"Intake","SectionOrder":1,"Position":7,"IsGroupOverview":true}}""";
        const string blankGroup = """{"Placement":{"Section":"Orders","Group":" \t\u00a0","SectionOrder":1,"Position":8,"IsGroupOverview":true}}""";
        const string nonBoolean = """{"Placement":{"Section":"Orders","Group":"New","SectionOrder":1,"Position":9,"IsGroupOverview":2}}""";
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "designer-upgrade.db");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string workspace = Guid.NewGuid().ToString("D");

        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            string[] migrations = [.. previous.Database.GetMigrations()];
            IMigrator migrator = previous.GetService<IMigrator>();
            await migrator.MigrateAsync(migrations[0], cancellationToken);
            await previous.Database.OpenConnectionAsync(cancellationToken);
            await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(
                previous, migrations, Array.IndexOf(migrations, _20261119120319_StoreReviewTimesInUtc.Id), cancellationToken);
            await migrator.MigrateAsync(previousMigration, cancellationToken);

            previous.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "designer", "Designer");
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO DesignerDomains (Id, WorkspaceId, Name, Purpose, Scope, Exclusions, Notes, ReviewStatus, Version)
                VALUES ('orders', {workspace}, 'Orders', '', '', '', '', 'Draft', 0);
                ALTER TABLE DesignerScenarios ADD COLUMN ExtraValue TEXT;
                INSERT INTO DesignerScenarios (WorkspaceId, DomainId, Id, Title, Narrative, Version, ExtraValue) VALUES
                    ({workspace}, 'orders', 'named', 'Named', {named}, 0, 'keep named'),
                    ({workspace}, 'orders', 'unnamed', 'Unnamed', {unnamed}, 0, 'keep unnamed'),
                    ({workspace}, 'orders', 'empty', 'Empty', {empty}, 0, 'keep empty'),
                    ({workspace}, 'orders', 'z-duplicate', 'Duplicate', {duplicate}, 0, 'keep duplicate'),
                    ({workspace}, 'orders', 'blank', 'Blank group', {blankGroup}, 0, 'keep blank'),
                    ({workspace}, 'orders', 'numeric', 'Numeric flag', {nonBoolean}, 0, 'keep numeric'),
                    ({workspace}, 'orders', 'unfiled', 'Unfiled', {"{}"}, 0, 'keep unfiled');
                """, cancellationToken);
        }

        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);

        await using EpicDbContext current = EpicDbContextFactory.Create(path);
        Assert.Equal(current.Database.GetMigrations(), await current.Database.GetAppliedMigrationsAsync(cancellationToken));
        string[] retained = [.. await current.Database.SqlQueryRaw<string>("""
            SELECT json_array(Id, Section, SectionGroup, SectionOrder, Position, IsGroupOverview, ExtraValue, json_type(Narrative, '$.Placement')) AS Value
            FROM DesignerScenarios
            ORDER BY COALESCE(SectionOrder, 2147483647), COALESCE(Position, 2147483647)
            """).ToListAsync(cancellationToken)];
        Assert.Equal(
            [
                """["named","Orders","Intake",1,2,1,"keep named",null]""",
                """["z-duplicate","Orders","Intake",1,7,0,"keep duplicate",null]""",
                """["blank","Orders",null,1,8,0,"keep blank",null]""",
                """["numeric","Orders","New",1,9,0,"keep numeric",null]""",
                """["unnamed","",null,2147483647,5,0,"keep unnamed",null]""",
                """["empty","",null,2147483647,6,0,"keep empty",null]""",
                """["unfiled",null,null,null,null,0,"keep unfiled",null]""",
            ],
            retained);

        foreach (string invalid in new[]
        {
            "UPDATE DesignerScenarios SET SectionOrder = NULL WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET IsGroupOverview = 2 WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET SectionGroup = NULL WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET SectionGroup = char(9, 160) WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET IsGroupOverview = 1, SectionGroup = 'Intake' WHERE Id = 'unnamed';",
            "UPDATE DesignerScenarios SET Section = char(9, 160) WHERE Id = 'named';"
        })
        {
            SqliteException error = await Assert.ThrowsAsync<SqliteException>(() =>
                current.Database.ExecuteSqlRawAsync(invalid, cancellationToken));
            Assert.Contains("CK_DesignerScenarios_Placement", error.Message, StringComparison.Ordinal);
        }

        SqliteException duplicateError = await Assert.ThrowsAsync<SqliteException>(() => current.Database.ExecuteSqlRawAsync(
            "UPDATE DesignerScenarios SET IsGroupOverview = 1 WHERE Id = 'z-duplicate';", cancellationToken));
        Assert.Contains("UNIQUE constraint failed", duplicateError.Message, StringComparison.Ordinal);
    }

    private static DomainInput DomainInput() => new("Order acquisition", "Acquire customer orders.", null, null, null, "Draft");

    private sealed class Fixture(TemporaryDirectory directory, ServiceProvider services, DesignerQueryLog queries)
        : IAsyncDisposable
    {
        public IDesignerDefinitions Definitions => services.GetRequiredService<IDesignerDefinitions>();
        public IWorkspaceCatalogQueryService Catalog => services.GetRequiredService<IWorkspaceCatalogQueryService>();
        public DesignerQueryLog Queries => queries;
        public string DatabasePath => Path.Combine(directory.Path, "designer.db");

        public static async Task<Fixture> CreateAsync(bool restrictWorkspace = true, TimeProvider? clock = null)
        {
            var directory = new TemporaryDirectory();
            string file = Path.Combine(directory.Path, "designer.db");
            ServiceProvider? provider = null;
            try
            {
                await EpicDatabaseMigrator.ApplyAsync(file, Cancellation);
                await DesignerPersistence.VerifySchemaAsync(file, null, Cancellation);
                var services = new ServiceCollection();
                var queries = new DesignerQueryLog();
                services.AddLogging(builder => builder.AddProvider(queries).AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Information));
                services.AddWorkspacePersistence(file, restrictWorkspace ? WorkspaceAccess.Only(s_workspace) : WorkspaceAccess.Unrestricted);
                services.AddSingleton(clock ?? TimeProvider.System);
                DesignerModule.ConfigureServices(services, file);
                provider = services.BuildServiceProvider();

                var workspace = new WorkspaceModel(s_workspace, WorkspaceCatalogScope.OrganizationId, "designer-fixture", "Designer fixture");
                var paths = new Dictionary<Guid, (string Path, string? ShortName)>();
                Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, paths, Cancellation));
                return new(directory, provider, queries);
            }
            catch
            {
                if (provider is not null)
                {
                    await provider.DisposeAsync();
                }

                directory.Dispose();
                throw;
            }
        }

        public Guid RegisterWorkspace()
        {
            var workspace = new WorkspaceModel(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "other", "Other");
            var paths = new Dictionary<Guid, (string Path, string? ShortName)>();
            Assert.True(services.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, paths, Cancellation));
            return workspace.Id;
        }

        public async ValueTask DisposeAsync()
        {
            await services.DisposeAsync();
            directory.Dispose();
        }
    }
}
