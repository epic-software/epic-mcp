using Epic.Database.Migrations;
using Epic.Mcp;
using Epic.Modules.WorkspaceCatalog;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies what the catalog tool returns through its production registration.
/// </summary>
[Property("Requirement", "workspace-catalog-contracts")]
public sealed class WorkspaceCatalogToolTests : IDisposable
{
    private static readonly Guid s_workspace = new("3f2504e0-4f89-41d3-9a0c-0305e82c3301");
    private static readonly Guid s_repository = new("7c9e6679-7425-40de-944b-e07fc1f90ae7");

    private readonly TemporaryDirectory _directory = new();

    private string DatabasePath => Path.Combine(_directory.Path, "epic.db");

    /// <inheritdoc/>
    public void Dispose() => _directory.Dispose();

    private Task<CallToolResult> Sut(CancellationToken cancellationToken) => RegisteredTools.InvokeAsync(new WorkspaceCatalogModule(), services =>
    {
        services.AddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(DatabasePath));
        services.AddSingleton<ICapabilityAuthorization>(new Epic.Mcp.Host.CapabilityAuthorization(null));
    }, "workspace_catalog", new { }, cancellationToken);

    /// <summary>
    /// The catalog names each workspace and repository by the members the apps and the other tools read.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    public async Task Read_RegisteredWorkspace_ReturnsItsRepositoriesInTheDeclaredShape(CancellationToken cancellationToken)
    {
        // Arrange
        await SeedAsync();

        // Act
        CallToolResult actual = await Sut(cancellationToken);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse();
        await Assert.That(actual.StructuredContent!.Value.GetRawText()).IsEqualTo(
            """{"workspaces":[{"id":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","code":"catalog","name":"Catalog","repositories":""" +
            """[{"id":"7c9e6679-7425-40de-944b-e07fc1f90ae7","name":"Repository","shortKey":"REPO"}]}]}""");
    }

    /// <summary>
    /// The catalog result has the shape the tool's output schema promises to a client.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Read_RegisteredWorkspace_MatchesTheDeclaredOutputSchema(CancellationToken cancellationToken)
    {
        // Arrange
        await SeedAsync();
        Tool tool = (await ToolSurface.ListAsync(new WorkspaceCatalogModule(), cancellationToken: cancellationToken)).Single();

        // Act
        CallToolResult actual = await Sut(cancellationToken);

        // Assert
        await Assert.That(ToolSurface.ResultProblems(tool, actual)).IsEmpty();
    }

    private async Task SeedAsync()
    {
        await TestDatabase.CreateAsync(DatabasePath);
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using EpicDbContext db = EpicDbContextFactory.Create(DatabasePath);
        db.InsertWorkspace(s_workspace.ToString("D"), organization, "catalog", "Catalog");
        db.InsertRepository(s_repository.ToString("D"), organization, s_workspace.ToString("D"), "Local", "REPO");
        db.InsertCheckout(s_repository.ToString("D"), s_workspace.ToString("D"), organization, "Repository", "REPOSITORY", "C:/repo");
    }
}
