using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Labs.Findings.Persistence.Migrations;

/// <summary>
/// Adds workspace storage to the same database and migration sequence as Findings.
/// </summary>
[DbContext(typeof(FindingsDbContext))]
[Migration("20261103140000_AddWorkspaces")]
public sealed class AddWorkspaces : Migration
{
    /// <inheritdoc/>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE epic_workspaces (
            id TEXT NOT NULL PRIMARY KEY,
            organization_id TEXT NOT NULL,
            code TEXT NOT NULL,
            name TEXT NOT NULL,
            UNIQUE (organization_id, code),
            UNIQUE (id, organization_id)
        );
        CREATE TABLE epic_repositories (
            id TEXT NOT NULL PRIMARY KEY,
            organization_id TEXT NOT NULL,
            origin TEXT NOT NULL CHECK (origin IN ('Unknown', 'Local', 'GitHub', 'AzureDevOps')),
            legacy_key TEXT,
            UNIQUE (organization_id, legacy_key),
            UNIQUE (id, organization_id)
        );
        CREATE TABLE epic_workspace_repositories (
            repository_id TEXT NOT NULL PRIMARY KEY,
            workspace_id TEXT NOT NULL,
            organization_id TEXT NOT NULL,
            checkout_name TEXT NOT NULL,
            checkout_name_key TEXT NOT NULL,
            UNIQUE (workspace_id, checkout_name_key),
            FOREIGN KEY (repository_id, organization_id) REFERENCES epic_repositories (id, organization_id),
            FOREIGN KEY (workspace_id, organization_id) REFERENCES epic_workspaces (id, organization_id)
        );
        CREATE TABLE epic_provider_connections (
            id TEXT NOT NULL PRIMARY KEY,
            organization_id TEXT NOT NULL,
            provider TEXT NOT NULL CHECK (provider IN ('GitHub', 'AzureDevOps')),
            service_url TEXT NOT NULL,
            UNIQUE (organization_id, provider, service_url),
            UNIQUE (id, organization_id)
        );
        CREATE TABLE epic_repository_remotes (
            repository_id TEXT NOT NULL,
            ordinal INTEGER NOT NULL CHECK (ordinal >= 0),
            organization_id TEXT NOT NULL,
            clone_url TEXT NOT NULL,
            connection_id TEXT,
            repository_locator TEXT,
            PRIMARY KEY (repository_id, ordinal),
            CHECK ((connection_id IS NULL) = (repository_locator IS NULL)),
            FOREIGN KEY (repository_id, organization_id) REFERENCES epic_repositories (id, organization_id),
            FOREIGN KEY (connection_id, organization_id) REFERENCES epic_provider_connections (id, organization_id)
        );
        """);

    /// <inheritdoc/>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE epic_repository_remotes;
        DROP TABLE epic_provider_connections;
        DROP TABLE epic_workspace_repositories;
        DROP TABLE epic_repositories;
        DROP TABLE epic_workspaces;
        """);
}
