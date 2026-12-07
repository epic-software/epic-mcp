using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class ScopeProviderConnectionsToWorkspaces : Migration
{
    /// <summary>
    /// Gives every workspace the endpoints it demonstrably uses: the endpoints that host its repositories and
    /// the endpoints of its Designer sources and work item references.
    /// </summary>
    /// <remarks>
    /// Until this migration an endpoint was visible to every workspace of its organization, and nothing
    /// recorded which workspace registered it. An endpoint that no workspace uses is therefore linked to no
    /// workspace. It keeps its identity and a workspace gets it back by registering the same address again.
    /// A Designer row counts only when its workspace is of the endpoint's organization, which is the rule
    /// that decided before whether the workspace could read the endpoint.
    /// </remarks>
    internal const string LinkUsedEndpoints = """
        INSERT INTO WorkspaceProviderConnections (WorkspaceId, ConnectionId, OrganizationId)
        SELECT checkout.WorkspaceId, remote.ConnectionId, remote.OrganizationId
        FROM RepositoryRemotes AS remote
        JOIN WorkspaceRepositories AS checkout
            ON checkout.RepositoryId = remote.RepositoryId AND checkout.OrganizationId = remote.OrganizationId
        WHERE remote.ConnectionId IS NOT NULL
        UNION
        SELECT source.WorkspaceId, connection.ConnectionId, connection.OrganizationId
        FROM DesignerGitRepositorySources AS source
        JOIN ProviderConnections AS connection ON connection.ConnectionId = source.ProviderConnectionId
        JOIN Workspaces AS workspace
            ON workspace.WorkspaceId = source.WorkspaceId AND workspace.OrganizationId = connection.OrganizationId
        UNION
        SELECT reference.WorkspaceId, connection.ConnectionId, connection.OrganizationId
        FROM DesignerWorkItemReferences AS reference
        JOIN ProviderConnections AS connection ON connection.ConnectionId = reference.ProviderConnectionId
        JOIN Workspaces AS workspace
            ON workspace.WorkspaceId = reference.WorkspaceId AND workspace.OrganizationId = connection.OrganizationId;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkspaceProviderConnections",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                ConnectionId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceProviderConnections", x => new { x.WorkspaceId, x.ConnectionId });
                table.ForeignKey(
                    name: "FK_WorkspaceProviderConnections_ProviderConnections_ConnectionId_OrganizationId",
                    columns: x => new { x.ConnectionId, x.OrganizationId },
                    principalTable: "ProviderConnections",
                    principalColumns: new[] { "ConnectionId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_WorkspaceProviderConnections_Workspaces_WorkspaceId_OrganizationId",
                    columns: x => new { x.WorkspaceId, x.OrganizationId },
                    principalTable: "Workspaces",
                    principalColumns: new[] { "WorkspaceId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceProviderConnections_ConnectionId_OrganizationId",
            table: "WorkspaceProviderConnections",
            columns: new[] { "ConnectionId", "OrganizationId" });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceProviderConnections_WorkspaceId_OrganizationId",
            table: "WorkspaceProviderConnections",
            columns: new[] { "WorkspaceId", "OrganizationId" });

        // The table and its rows commit together, so no host ever sees the new scope without the existing use.
        migrationBuilder.Sql(LinkUsedEndpoints);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The workspace scope of provider connections cannot be downgraded. Restore a matching database backup.");
}
