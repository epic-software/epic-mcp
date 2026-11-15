using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261114183144_ConsolidatedBaseline : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BoundedContexts",
            columns: table => new
            {
                ContextId = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Purpose = table.Column<string>(type: "TEXT", nullable: false),
                Scope = table.Column<string>(type: "TEXT", nullable: false),
                Exclusions = table.Column<string>(type: "TEXT", nullable: false),
                Notes = table.Column<string>(type: "TEXT", nullable: false),
                ReviewStatus = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BoundedContexts", x => x.ContextId);
                table.CheckConstraint("CK_BoundedContexts_Name", "length(trim(Name)) > 0");
                table.CheckConstraint("CK_BoundedContexts_Purpose", "length(trim(Purpose)) > 0");
                table.CheckConstraint("CK_BoundedContexts_ReviewStatus", "ReviewStatus IN ('Draft', 'Approved')");
            });

        migrationBuilder.CreateTable(
            name: "ConfigurationSpecs",
            columns: table => new
            {
                OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                Json = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConfigurationSpecs", x => x.OwnerId);
                table.CheckConstraint("CK_ConfigurationSpecs_Json", "json_valid(Json) AND json_extract(Json, '$.id') IS OwnerId");
            });

        migrationBuilder.CreateTable(
            name: "ContentRevisions",
            columns: table => new
            {
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                RevisionId = table.Column<string>(type: "TEXT", nullable: false),
                ReferenceJson = table.Column<string>(type: "TEXT", nullable: false),
                EvidenceSchemaVersion = table.Column<int>(type: "INTEGER", nullable: false),
                ContentJson = table.Column<string>(type: "TEXT", nullable: false),
                BlockMetadata = table.Column<string>(type: "TEXT", nullable: true),
                DigestSha256 = table.Column<string>(type: "TEXT", nullable: false),
                RepositoryKey = table.Column<string>(type: "TEXT", nullable: false),
                Severity = table.Column<string>(type: "TEXT", nullable: false),
                ShortDescription = table.Column<string>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                ReportBytes = table.Column<byte[]>(type: "BLOB", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ContentRevisions", x => new { x.RepositoryId, x.RevisionId });
                table.CheckConstraint("CK_ContentRevisions_Digest", "length(DigestSha256) = 64 AND DigestSha256 NOT GLOB '*[^0-9a-f]*'");
                table.CheckConstraint("CK_ContentRevisions_Schema", "EvidenceSchemaVersion > 0");
            });

        migrationBuilder.CreateTable(
            name: "Indexes",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Description = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Indexes", x => new { x.WorkspaceId, x.IndexKey });
            });

        migrationBuilder.CreateTable(
            name: "ProviderConnections",
            columns: table => new
            {
                ConnectionId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                Provider = table.Column<string>(type: "TEXT", nullable: false),
                ServiceUrl = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProviderConnections", x => x.ConnectionId);
                table.UniqueConstraint("AK_ProviderConnections_ConnectionId_OrganizationId", x => new { x.ConnectionId, x.OrganizationId });
                table.CheckConstraint("CK_ProviderConnections_Provider", "Provider IN ('GitHub', 'AzureDevOps')");
            });

        migrationBuilder.CreateTable(
            name: "PullRequests",
            columns: table => new
            {
                PullRequestId = table.Column<string>(type: "TEXT", nullable: false),
                Number = table.Column<long>(type: "INTEGER", nullable: true),
                ExternalReference = table.Column<string>(type: "TEXT", nullable: true),
                SourceRepository = table.Column<string>(type: "TEXT", nullable: true),
                SourceRefName = table.Column<string>(type: "TEXT", nullable: true),
                TargetRefName = table.Column<string>(type: "TEXT", nullable: true),
                Title = table.Column<string>(type: "TEXT", nullable: true),
                Status = table.Column<string>(type: "TEXT", nullable: true),
                IsDraft = table.Column<bool>(type: "INTEGER", nullable: true),
                CreatedBy = table.Column<string>(type: "TEXT", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                ClosedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                WebUrl = table.Column<string>(type: "TEXT", nullable: true),
                ObservedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                ProviderPrKey = table.Column<string>(type: "TEXT", nullable: false),
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                NativeRepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                ProviderOrganization = table.Column<string>(type: "TEXT", nullable: false),
                Provider = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PullRequests", x => x.PullRequestId);
                table.UniqueConstraint("AK_PullRequests_RepositoryId_PullRequestId", x => new { x.RepositoryId, x.PullRequestId });
                table.CheckConstraint("CK_PullRequests_Identity", "(Number IS NOT NULL AND Number > 0 AND ProviderPrKey = 'number:' || CAST(Number AS TEXT))\r\nOR (Number IS NULL AND ExternalReference IS NOT NULL AND length(trim(ExternalReference)) > 0\r\n    AND ProviderPrKey = 'external:' || ExternalReference)");
            });

        migrationBuilder.CreateTable(
            name: "Repositories",
            columns: table => new
            {
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                Origin = table.Column<string>(type: "TEXT", nullable: false),
                ShortName = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Repositories", x => x.RepositoryId);
                table.UniqueConstraint("AK_Repositories_RepositoryId_OrganizationId", x => new { x.RepositoryId, x.OrganizationId });
                table.CheckConstraint("CK_Repositories_Origin", "Origin IN ('Unknown', 'Local', 'GitHub', 'AzureDevOps')");
            });

        migrationBuilder.CreateTable(
            name: "SettingsDocuments",
            columns: table => new
            {
                OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                Json = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SettingsDocuments", x => x.OwnerId);
                table.CheckConstraint("CK_SettingsDocuments_Json", "json_valid(Json)");
            });

        migrationBuilder.CreateTable(
            name: "Workspaces",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                Code = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Workspaces", x => x.WorkspaceId);
                table.UniqueConstraint("AK_Workspaces_WorkspaceId_OrganizationId", x => new { x.WorkspaceId, x.OrganizationId });
            });

        migrationBuilder.CreateTable(
            name: "Concepts",
            columns: table => new
            {
                ConceptId = table.Column<string>(type: "TEXT", nullable: false),
                ContextId = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                Definition = table.Column<string>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", nullable: true),
                Notes = table.Column<string>(type: "TEXT", nullable: false),
                ReviewStatus = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Concepts", x => x.ConceptId);
                table.UniqueConstraint("AK_Concepts_ContextId_ConceptId", x => new { x.ContextId, x.ConceptId });
                table.CheckConstraint("CK_Concepts_Kind", "Kind IN ('AggregateRoot', 'Entity', 'ValueObject')");
                table.CheckConstraint("CK_Concepts_ReviewStatus", "ReviewStatus IN ('Draft', 'Approved')");
                table.CheckConstraint("CK_Concepts_Text", "length(trim(Name)) > 0 AND length(trim(Definition)) > 0");
                table.ForeignKey(
                    name: "FK_Concepts_BoundedContexts_ContextId",
                    column: x => x.ContextId,
                    principalTable: "BoundedContexts",
                    principalColumn: "ContextId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexDossiers",
            columns: table => new
            {
                DossierId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexDossiers", x => x.DossierId);
                table.ForeignKey(
                    name: "FK_IndexDossiers_Indexes_WorkspaceId_IndexKey",
                    columns: x => new { x.WorkspaceId, x.IndexKey },
                    principalTable: "Indexes",
                    principalColumns: new[] { "WorkspaceId", "IndexKey" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexFolders",
            columns: table => new
            {
                FolderId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                NameKey = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexFolders", x => x.FolderId);
                table.UniqueConstraint("AK_IndexFolders_WorkspaceId_IndexKey_FolderId", x => new { x.WorkspaceId, x.IndexKey, x.FolderId });
                table.ForeignKey(
                    name: "FK_IndexFolders_Indexes_WorkspaceId_IndexKey",
                    columns: x => new { x.WorkspaceId, x.IndexKey },
                    principalTable: "Indexes",
                    principalColumns: new[] { "WorkspaceId", "IndexKey" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Findings",
            columns: table => new
            {
                FindingId = table.Column<string>(type: "TEXT", nullable: false),
                OwnerReference = table.Column<string>(type: "TEXT", nullable: false),
                SourceFlagId = table.Column<string>(type: "TEXT", nullable: false),
                InitialRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                CurrentRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                CreatedUtcTicks = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtcTicks = table.Column<long>(type: "INTEGER", nullable: false),
                CreatedOffsetMinutes = table.Column<short>(type: "INTEGER", nullable: false),
                PullRequestId = table.Column<string>(type: "TEXT", nullable: true),
                UpdatedOffsetMinutes = table.Column<short>(type: "INTEGER", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Findings", x => x.FindingId);
                table.UniqueConstraint("AK_Findings_RepositoryId_FindingId_InitialRevisionId", x => new { x.RepositoryId, x.FindingId, x.InitialRevisionId });
                table.CheckConstraint("CK_Findings_Chronology", "UpdatedUtcTicks >= CreatedUtcTicks");
                table.CheckConstraint("CK_Findings_Offsets", "CreatedOffsetMinutes BETWEEN -840 AND 840 AND UpdatedOffsetMinutes BETWEEN -840 AND 840");
                table.CheckConstraint("CK_Findings_Version", "Version >= 0");
                table.ForeignKey(
                    name: "FK_Findings_ContentRevisions_RepositoryId_CurrentRevisionId",
                    columns: x => new { x.RepositoryId, x.CurrentRevisionId },
                    principalTable: "ContentRevisions",
                    principalColumns: new[] { "RepositoryId", "RevisionId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Findings_ContentRevisions_RepositoryId_InitialRevisionId",
                    columns: x => new { x.RepositoryId, x.InitialRevisionId },
                    principalTable: "ContentRevisions",
                    principalColumns: new[] { "RepositoryId", "RevisionId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Findings_PullRequests_RepositoryId_PullRequestId",
                    columns: x => new { x.RepositoryId, x.PullRequestId },
                    principalTable: "PullRequests",
                    principalColumns: new[] { "RepositoryId", "PullRequestId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Flags",
            columns: table => new
            {
                FlagId = table.Column<string>(type: "TEXT", nullable: false),
                OwnerReference = table.Column<string>(type: "TEXT", nullable: false),
                State = table.Column<string>(type: "TEXT", nullable: false),
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                RevisionId = table.Column<string>(type: "TEXT", nullable: false),
                RaisedUtcTicks = table.Column<long>(type: "INTEGER", nullable: false),
                RaisedBy = table.Column<string>(type: "TEXT", nullable: false),
                PullRequestId = table.Column<string>(type: "TEXT", nullable: true),
                RaisedOffsetMinutes = table.Column<short>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Flags", x => x.FlagId);
                table.UniqueConstraint("AK_Flags_RepositoryId_FlagId_RevisionId", x => new { x.RepositoryId, x.FlagId, x.RevisionId });
                table.CheckConstraint("CK_Flags_RaisedOffset", "RaisedOffsetMinutes BETWEEN -840 AND 840");
                table.ForeignKey(
                    name: "FK_Flags_ContentRevisions_RepositoryId_RevisionId",
                    columns: x => new { x.RepositoryId, x.RevisionId },
                    principalTable: "ContentRevisions",
                    principalColumns: new[] { "RepositoryId", "RevisionId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Flags_PullRequests_RepositoryId_PullRequestId",
                    columns: x => new { x.RepositoryId, x.PullRequestId },
                    principalTable: "PullRequests",
                    principalColumns: new[] { "RepositoryId", "PullRequestId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "WorkspacePullRequestReviews",
            columns: table => new
            {
                PullRequestId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspacePullRequestReviews", x => x.PullRequestId);
                table.ForeignKey(
                    name: "FK_WorkspacePullRequestReviews_PullRequests_PullRequestId",
                    column: x => x.PullRequestId,
                    principalTable: "PullRequests",
                    principalColumn: "PullRequestId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RepositoryRemotes",
            columns: table => new
            {
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                Ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                CloneUrl = table.Column<string>(type: "TEXT", nullable: false),
                ConnectionId = table.Column<string>(type: "TEXT", nullable: true),
                RepositoryLocator = table.Column<string>(type: "TEXT", nullable: true),
                ProviderIdentity = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RepositoryRemotes", x => new { x.RepositoryId, x.Ordinal });
                table.CheckConstraint("CK_RepositoryRemotes_HostedTarget", "(ConnectionId IS NULL) = (RepositoryLocator IS NULL)");
                table.CheckConstraint("CK_RepositoryRemotes_Ordinal", "Ordinal >= 0");
                table.ForeignKey(
                    name: "FK_RepositoryRemotes_ProviderConnections_ConnectionId_OrganizationId",
                    columns: x => new { x.ConnectionId, x.OrganizationId },
                    principalTable: "ProviderConnections",
                    principalColumns: new[] { "ConnectionId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RepositoryRemotes_Repositories_RepositoryId_OrganizationId",
                    columns: x => new { x.RepositoryId, x.OrganizationId },
                    principalTable: "Repositories",
                    principalColumns: new[] { "RepositoryId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "WorkspaceContextBindings",
            columns: table => new
            {
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                Authority = table.Column<string>(type: "TEXT", nullable: false),
                Scope = table.Column<string>(type: "TEXT", nullable: false),
                ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceContextBindings", x => new { x.OrganizationId, x.Authority, x.Scope, x.ExternalId });
                table.CheckConstraint("CK_WorkspaceContextBindings_Authority", "length(Authority) BETWEEN 1 AND 256");
                table.CheckConstraint("CK_WorkspaceContextBindings_ExternalId", "length(ExternalId) BETWEEN 1 AND 512");
                table.CheckConstraint("CK_WorkspaceContextBindings_Scope", "Scope IN ('thread', 'project')");
                table.ForeignKey(
                    name: "FK_WorkspaceContextBindings_Workspaces_WorkspaceId_OrganizationId",
                    columns: x => new { x.WorkspaceId, x.OrganizationId },
                    principalTable: "Workspaces",
                    principalColumns: new[] { "WorkspaceId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "WorkspaceRepositories",
            columns: table => new
            {
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                CheckoutName = table.Column<string>(type: "TEXT", nullable: false),
                CheckoutNameKey = table.Column<string>(type: "TEXT", nullable: false),
                CheckoutPath = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceRepositories", x => x.RepositoryId);
                table.ForeignKey(
                    name: "FK_WorkspaceRepositories_Repositories_RepositoryId_OrganizationId",
                    columns: x => new { x.RepositoryId, x.OrganizationId },
                    principalTable: "Repositories",
                    principalColumns: new[] { "RepositoryId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_WorkspaceRepositories_Workspaces_WorkspaceId_OrganizationId",
                    columns: x => new { x.WorkspaceId, x.OrganizationId },
                    principalTable: "Workspaces",
                    principalColumns: new[] { "WorkspaceId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ConceptFields",
            columns: table => new
            {
                FieldId = table.Column<string>(type: "TEXT", nullable: false),
                ContextId = table.Column<string>(type: "TEXT", nullable: false),
                ConceptId = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                DataType = table.Column<string>(type: "TEXT", nullable: false),
                Required = table.Column<bool>(type: "INTEGER", nullable: false),
                Notes = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConceptFields", x => x.FieldId);
                table.CheckConstraint("CK_ConceptFields_DataType", "length(trim(DataType)) BETWEEN 1 AND 120");
                table.CheckConstraint("CK_ConceptFields_Name", "length(trim(Name)) BETWEEN 1 AND 200");
                table.CheckConstraint("CK_ConceptFields_Required", "Required IN (0, 1)");
                table.ForeignKey(
                    name: "FK_ConceptFields_Concepts_ContextId_ConceptId",
                    columns: x => new { x.ContextId, x.ConceptId },
                    principalTable: "Concepts",
                    principalColumns: new[] { "ContextId", "ConceptId" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ConceptRelationships",
            columns: table => new
            {
                ContextId = table.Column<string>(type: "TEXT", nullable: false),
                SourceId = table.Column<string>(type: "TEXT", nullable: false),
                Role = table.Column<string>(type: "TEXT", nullable: false),
                TargetId = table.Column<string>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConceptRelationships", x => new { x.ContextId, x.SourceId, x.Role });
                table.CheckConstraint("CK_ConceptRelationships_Containment", "Kind = 'References' OR SourceId <> TargetId");
                table.CheckConstraint("CK_ConceptRelationships_Kind", "Kind IN ('Contains', 'References')");
                table.CheckConstraint("CK_ConceptRelationships_Role", "length(trim(Role)) BETWEEN 1 AND 120");
                table.ForeignKey(
                    name: "FK_ConceptRelationships_Concepts_ContextId_SourceId",
                    columns: x => new { x.ContextId, x.SourceId },
                    principalTable: "Concepts",
                    principalColumns: new[] { "ContextId", "ConceptId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ConceptRelationships_Concepts_ContextId_TargetId",
                    columns: x => new { x.ContextId, x.TargetId },
                    principalTable: "Concepts",
                    principalColumns: new[] { "ContextId", "ConceptId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexRecordings",
            columns: table => new
            {
                RecordingId = table.Column<string>(type: "TEXT", nullable: false),
                DossierId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexRecordings", x => x.RecordingId);
                table.UniqueConstraint("AK_IndexRecordings_DossierId_RecordingId", x => new { x.DossierId, x.RecordingId });
                table.ForeignKey(
                    name: "FK_IndexRecordings_IndexDossiers_DossierId",
                    column: x => x.DossierId,
                    principalTable: "IndexDossiers",
                    principalColumn: "DossierId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexStatementRevisions",
            columns: table => new
            {
                DossierId = table.Column<string>(type: "TEXT", nullable: false),
                StatementRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                StatementId = table.Column<string>(type: "TEXT", nullable: false),
                Markdown = table.Column<string>(type: "TEXT", nullable: false),
                Sources = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexStatementRevisions", x => new { x.DossierId, x.StatementRevisionId });
                table.ForeignKey(
                    name: "FK_IndexStatementRevisions_IndexDossiers_DossierId",
                    column: x => x.DossierId,
                    principalTable: "IndexDossiers",
                    principalColumn: "DossierId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexDocuments",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                DocumentId = table.Column<string>(type: "TEXT", nullable: false),
                FolderId = table.Column<string>(type: "TEXT", nullable: false),
                OriginalFileName = table.Column<string>(type: "TEXT", nullable: false),
                FileNameKey = table.Column<string>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Description = table.Column<string>(type: "TEXT", nullable: false),
                Size = table.Column<long>(type: "INTEGER", nullable: false),
                Digest = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexDocuments", x => new { x.WorkspaceId, x.IndexKey, x.DocumentId });
                table.CheckConstraint("CK_IndexDocuments_Size", "Size BETWEEN 0 AND 10485760");
                table.ForeignKey(
                    name: "FK_IndexDocuments_IndexFolders_WorkspaceId_IndexKey_FolderId",
                    columns: x => new { x.WorkspaceId, x.IndexKey, x.FolderId },
                    principalTable: "IndexFolders",
                    principalColumns: new[] { "WorkspaceId", "IndexKey", "FolderId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FindingCommentPublications",
            columns: table => new
            {
                OperationKey = table.Column<string>(type: "TEXT", nullable: false),
                FindingId = table.Column<string>(type: "TEXT", nullable: false),
                RequestFingerprint = table.Column<byte[]>(type: "BLOB", nullable: false),
                Status = table.Column<string>(type: "TEXT", nullable: false),
                ReceiptJson = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FindingCommentPublications", x => x.OperationKey);
                table.CheckConstraint("CK_FindingCommentPublications_Fingerprint", "length(RequestFingerprint) = 32");
                table.CheckConstraint("CK_FindingCommentPublications_Status", "Status IN ('Uncertain', 'Rejected', 'Posted')");
                table.ForeignKey(
                    name: "FK_FindingCommentPublications_Findings_FindingId",
                    column: x => x.FindingId,
                    principalTable: "Findings",
                    principalColumn: "FindingId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FindingDisplayNumbers",
            columns: table => new
            {
                Number = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                FindingId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FindingDisplayNumbers", x => x.Number);
                table.ForeignKey(
                    name: "FK_FindingDisplayNumbers_Findings_FindingId",
                    column: x => x.FindingId,
                    principalTable: "Findings",
                    principalColumn: "FindingId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "FindingNotes",
            columns: table => new
            {
                NoteId = table.Column<string>(type: "TEXT", nullable: false),
                FindingId = table.Column<string>(type: "TEXT", nullable: false),
                Body = table.Column<string>(type: "TEXT", nullable: false),
                PlacementJson = table.Column<string>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                Ordinal = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FindingNotes", x => new { x.FindingId, x.NoteId });
                table.CheckConstraint("CK_FindingNotes_Ordinal", "Ordinal >= 0");
                table.ForeignKey(
                    name: "FK_FindingNotes_Findings_FindingId",
                    column: x => x.FindingId,
                    principalTable: "Findings",
                    principalColumn: "FindingId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "FindingRegistrationReceipts",
            columns: table => new
            {
                OperationKey = table.Column<string>(type: "TEXT", nullable: false),
                RequestFingerprint = table.Column<byte[]>(type: "BLOB", nullable: false),
                FindingId = table.Column<string>(type: "TEXT", nullable: false),
                CommittedUtcTicks = table.Column<long>(type: "INTEGER", nullable: false),
                CommittedOffsetMinutes = table.Column<short>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FindingRegistrationReceipts", x => x.OperationKey);
                table.CheckConstraint("CK_FindingRegistrationReceipts_Fingerprint", "length(RequestFingerprint) = 32");
                table.ForeignKey(
                    name: "FK_FindingRegistrationReceipts_Findings_FindingId",
                    column: x => x.FindingId,
                    principalTable: "Findings",
                    principalColumn: "FindingId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FlagDecisions",
            columns: table => new
            {
                FlagId = table.Column<string>(type: "TEXT", nullable: false),
                OperationKey = table.Column<string>(type: "TEXT", nullable: false),
                DecidedBy = table.Column<string>(type: "TEXT", nullable: false),
                DecidedUtcTicks = table.Column<long>(type: "INTEGER", nullable: false),
                FindingId = table.Column<string>(type: "TEXT", nullable: true),
                AcceptedRevisionJson = table.Column<string>(type: "TEXT", nullable: true),
                Reason = table.Column<string>(type: "TEXT", nullable: true),
                DecidedOffsetMinutes = table.Column<short>(type: "INTEGER", nullable: false),
                FindingInitialRevisionId = table.Column<string>(type: "TEXT", nullable: true),
                Outcome = table.Column<string>(type: "TEXT", nullable: false),
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                ReviewedRevisionId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FlagDecisions", x => x.FlagId);
                table.CheckConstraint("CK_FlagDecisions_Actor", "length(trim(DecidedBy)) > 0");
                table.CheckConstraint("CK_FlagDecisions_Offset", "DecidedOffsetMinutes BETWEEN -840 AND 840");
                table.CheckConstraint("CK_FlagDecisions_Outcome", "(Outcome = 'Accepted' AND FindingId IS NOT NULL AND FindingInitialRevisionId IS NOT NULL) OR (Outcome = 'Dismissed' AND FindingId IS NULL AND FindingInitialRevisionId IS NULL)");
                table.ForeignKey(
                    name: "FK_FlagDecisions_Findings_RepositoryId_FindingId_FindingInitialRevisionId",
                    columns: x => new { x.RepositoryId, x.FindingId, x.FindingInitialRevisionId },
                    principalTable: "Findings",
                    principalColumns: new[] { "RepositoryId", "FindingId", "InitialRevisionId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FlagDecisions_Flags_RepositoryId_FlagId_ReviewedRevisionId",
                    columns: x => new { x.RepositoryId, x.FlagId, x.ReviewedRevisionId },
                    principalTable: "Flags",
                    principalColumns: new[] { "RepositoryId", "FlagId", "RevisionId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FlagDisplayNumbers",
            columns: table => new
            {
                Number = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                FlagId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FlagDisplayNumbers", x => x.Number);
                table.ForeignKey(
                    name: "FK_FlagDisplayNumbers_Flags_FlagId",
                    column: x => x.FlagId,
                    principalTable: "Flags",
                    principalColumn: "FlagId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "IndexRecordingRevisions",
            columns: table => new
            {
                DossierId = table.Column<string>(type: "TEXT", nullable: false),
                RecordingRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                RecordingId = table.Column<string>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Markdown = table.Column<string>(type: "TEXT", nullable: false),
                Embeds = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexRecordingRevisions", x => new { x.DossierId, x.RecordingRevisionId });
                table.ForeignKey(
                    name: "FK_IndexRecordingRevisions_IndexRecordings_DossierId_RecordingId",
                    columns: x => new { x.DossierId, x.RecordingId },
                    principalTable: "IndexRecordings",
                    principalColumns: new[] { "DossierId", "RecordingId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexDocumentPayloads",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                DocumentId = table.Column<string>(type: "TEXT", nullable: false),
                MarkdownBytes = table.Column<byte[]>(type: "BLOB", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexDocumentPayloads", x => new { x.WorkspaceId, x.IndexKey, x.DocumentId });
                table.ForeignKey(
                    name: "FK_IndexDocumentPayloads_IndexDocuments_WorkspaceId_IndexKey_DocumentId",
                    columns: x => new { x.WorkspaceId, x.IndexKey, x.DocumentId },
                    principalTable: "IndexDocuments",
                    principalColumns: new[] { "WorkspaceId", "IndexKey", "DocumentId" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "IndexSummaryRequests",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                DocumentId = table.Column<string>(type: "TEXT", nullable: false),
                RequestId = table.Column<string>(type: "TEXT", nullable: false),
                SuggestTitle = table.Column<bool>(type: "INTEGER", nullable: false),
                Completed = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexSummaryRequests", x => new { x.WorkspaceId, x.IndexKey, x.DocumentId });
                table.ForeignKey(
                    name: "FK_IndexSummaryRequests_IndexDocuments_WorkspaceId_IndexKey_DocumentId",
                    columns: x => new { x.WorkspaceId, x.IndexKey, x.DocumentId },
                    principalTable: "IndexDocuments",
                    principalColumns: new[] { "WorkspaceId", "IndexKey", "DocumentId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexUploadReceipts",
            columns: table => new
            {
                UploadId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                DocumentId = table.Column<string>(type: "TEXT", nullable: false),
                RequestHash = table.Column<string>(type: "TEXT", nullable: false),
                ReceiptJson = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexUploadReceipts", x => x.UploadId);
                table.ForeignKey(
                    name: "FK_IndexUploadReceipts_IndexDocuments_WorkspaceId_IndexKey_DocumentId",
                    columns: x => new { x.WorkspaceId, x.IndexKey, x.DocumentId },
                    principalTable: "IndexDocuments",
                    principalColumns: new[] { "WorkspaceId", "IndexKey", "DocumentId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexDossierRevisions",
            columns: table => new
            {
                RevisionId = table.Column<string>(type: "TEXT", nullable: false),
                DossierId = table.Column<string>(type: "TEXT", nullable: false),
                MainRecordingRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Description = table.Column<string>(type: "TEXT", nullable: false),
                ExecutiveSummary = table.Column<string>(type: "TEXT", nullable: false),
                RequestHash = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexDossierRevisions", x => x.RevisionId);
                table.UniqueConstraint("AK_IndexDossierRevisions_DossierId_RevisionId", x => new { x.DossierId, x.RevisionId });
                table.ForeignKey(
                    name: "FK_IndexDossierRevisions_IndexDossiers_DossierId",
                    column: x => x.DossierId,
                    principalTable: "IndexDossiers",
                    principalColumn: "DossierId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndexDossierRevisions_IndexRecordingRevisions_DossierId_MainRecordingRevisionId",
                    columns: x => new { x.DossierId, x.MainRecordingRevisionId },
                    principalTable: "IndexRecordingRevisions",
                    principalColumns: new[] { "DossierId", "RecordingRevisionId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexDossierPageLinks",
            columns: table => new
            {
                RevisionId = table.Column<string>(type: "TEXT", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                DossierId = table.Column<string>(type: "TEXT", nullable: false),
                RecordingRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                WhenToRead = table.Column<string>(type: "TEXT", nullable: false),
                ParentPageId = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexDossierPageLinks", x => new { x.RevisionId, x.Position });
                table.ForeignKey(
                    name: "FK_IndexDossierPageLinks_IndexDossierRevisions_DossierId_RevisionId",
                    columns: x => new { x.DossierId, x.RevisionId },
                    principalTable: "IndexDossierRevisions",
                    principalColumns: new[] { "DossierId", "RevisionId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndexDossierPageLinks_IndexRecordingRevisions_DossierId_RecordingRevisionId",
                    columns: x => new { x.DossierId, x.RecordingRevisionId },
                    principalTable: "IndexRecordingRevisions",
                    principalColumns: new[] { "DossierId", "RecordingRevisionId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndexDossierPageLinks_IndexRecordings_DossierId_ParentPageId",
                    columns: x => new { x.DossierId, x.ParentPageId },
                    principalTable: "IndexRecordings",
                    principalColumns: new[] { "DossierId", "RecordingId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "IndexDossierSources",
            columns: table => new
            {
                RevisionId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                DocumentId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexDossierSources", x => new { x.RevisionId, x.WorkspaceId, x.IndexKey, x.DocumentId });
                table.ForeignKey(
                    name: "FK_IndexDossierSources_IndexDocuments_WorkspaceId_IndexKey_DocumentId",
                    columns: x => new { x.WorkspaceId, x.IndexKey, x.DocumentId },
                    principalTable: "IndexDocuments",
                    principalColumns: new[] { "WorkspaceId", "IndexKey", "DocumentId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_IndexDossierSources_IndexDossierRevisions_RevisionId",
                    column: x => x.RevisionId,
                    principalTable: "IndexDossierRevisions",
                    principalColumn: "RevisionId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ConceptFields_ContextId_ConceptId_Name",
            table: "ConceptFields",
            columns: new[] { "ContextId", "ConceptId", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ConceptRelationships_ContextId_TargetId",
            table: "ConceptRelationships",
            columns: new[] { "ContextId", "TargetId" });

        migrationBuilder.CreateIndex(
            name: "IX_Concepts_ContextId_Name",
            table: "Concepts",
            columns: new[] { "ContextId", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FindingCommentPublications_FindingId_Status",
            table: "FindingCommentPublications",
            columns: new[] { "FindingId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_FindingDisplayNumbers_FindingId",
            table: "FindingDisplayNumbers",
            column: "FindingId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FindingNotes_FindingId_Ordinal",
            table: "FindingNotes",
            columns: new[] { "FindingId", "Ordinal" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FindingRegistrationReceipts_FindingId",
            table: "FindingRegistrationReceipts",
            column: "FindingId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Findings_CreatedUtcTicks_FindingId",
            table: "Findings",
            columns: new[] { "CreatedUtcTicks", "FindingId" },
            descending: new[] { true, false });

        migrationBuilder.CreateIndex(
            name: "IX_Findings_RepositoryId_CurrentRevisionId",
            table: "Findings",
            columns: new[] { "RepositoryId", "CurrentRevisionId" });

        migrationBuilder.CreateIndex(
            name: "IX_Findings_RepositoryId_InitialRevisionId",
            table: "Findings",
            columns: new[] { "RepositoryId", "InitialRevisionId" });

        migrationBuilder.CreateIndex(
            name: "IX_Findings_RepositoryId_PullRequestId",
            table: "Findings",
            columns: new[] { "RepositoryId", "PullRequestId" });

        migrationBuilder.CreateIndex(
            name: "IX_Findings_UpdatedUtcTicks_FindingId",
            table: "Findings",
            columns: new[] { "UpdatedUtcTicks", "FindingId" });

        migrationBuilder.CreateIndex(
            name: "IX_FlagDecisions_FindingId",
            table: "FlagDecisions",
            column: "FindingId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FlagDecisions_RepositoryId_FindingId_FindingInitialRevisionId",
            table: "FlagDecisions",
            columns: new[] { "RepositoryId", "FindingId", "FindingInitialRevisionId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FlagDecisions_RepositoryId_FlagId_ReviewedRevisionId",
            table: "FlagDecisions",
            columns: new[] { "RepositoryId", "FlagId", "ReviewedRevisionId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FlagDisplayNumbers_FlagId",
            table: "FlagDisplayNumbers",
            column: "FlagId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Flags_RaisedUtcTicks_FlagId",
            table: "Flags",
            columns: new[] { "RaisedUtcTicks", "FlagId" },
            descending: new[] { true, false });

        migrationBuilder.CreateIndex(
            name: "IX_Flags_RepositoryId_PullRequestId",
            table: "Flags",
            columns: new[] { "RepositoryId", "PullRequestId" });

        migrationBuilder.CreateIndex(
            name: "IX_Flags_RepositoryId_RevisionId",
            table: "Flags",
            columns: new[] { "RepositoryId", "RevisionId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDocuments_FolderId_FileNameKey",
            table: "IndexDocuments",
            columns: new[] { "FolderId", "FileNameKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_IndexDocuments_WorkspaceId_IndexKey_FolderId",
            table: "IndexDocuments",
            columns: new[] { "WorkspaceId", "IndexKey", "FolderId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierPageLinks_DossierId_ParentPageId",
            table: "IndexDossierPageLinks",
            columns: new[] { "DossierId", "ParentPageId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierPageLinks_DossierId_RecordingRevisionId",
            table: "IndexDossierPageLinks",
            columns: new[] { "DossierId", "RecordingRevisionId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierPageLinks_DossierId_RevisionId",
            table: "IndexDossierPageLinks",
            columns: new[] { "DossierId", "RevisionId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierPageLinks_RevisionId_RecordingRevisionId",
            table: "IndexDossierPageLinks",
            columns: new[] { "RevisionId", "RecordingRevisionId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierRevisions_DossierId_MainRecordingRevisionId",
            table: "IndexDossierRevisions",
            columns: new[] { "DossierId", "MainRecordingRevisionId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierRevisions_DossierId_Sequence",
            table: "IndexDossierRevisions",
            columns: new[] { "DossierId", "Sequence" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossiers_WorkspaceId_IndexKey",
            table: "IndexDossiers",
            columns: new[] { "WorkspaceId", "IndexKey" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierSources_WorkspaceId_IndexKey_DocumentId",
            table: "IndexDossierSources",
            columns: new[] { "WorkspaceId", "IndexKey", "DocumentId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexFolders_WorkspaceId_IndexKey_NameKey",
            table: "IndexFolders",
            columns: new[] { "WorkspaceId", "IndexKey", "NameKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_IndexRecordingRevisions_DossierId_RecordingId",
            table: "IndexRecordingRevisions",
            columns: new[] { "DossierId", "RecordingId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexSummaryRequests_RequestId",
            table: "IndexSummaryRequests",
            column: "RequestId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_IndexUploadReceipts_WorkspaceId_IndexKey_DocumentId",
            table: "IndexUploadReceipts",
            columns: new[] { "WorkspaceId", "IndexKey", "DocumentId" });

        migrationBuilder.CreateIndex(
            name: "IX_ProviderConnections_OrganizationId_Provider_ServiceUrl",
            table: "ProviderConnections",
            columns: new[] { "OrganizationId", "Provider", "ServiceUrl" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_PullRequests_RepositoryId_ProviderPrKey_Provider_ProviderOrganization_NativeRepositoryId",
            table: "PullRequests",
            columns: new[] { "RepositoryId", "ProviderPrKey", "Provider", "ProviderOrganization", "NativeRepositoryId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RepositoryRemotes_ConnectionId_OrganizationId",
            table: "RepositoryRemotes",
            columns: new[] { "ConnectionId", "OrganizationId" });

        migrationBuilder.CreateIndex(
            name: "IX_RepositoryRemotes_RepositoryId_OrganizationId",
            table: "RepositoryRemotes",
            columns: new[] { "RepositoryId", "OrganizationId" });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceContextBindings_WorkspaceId_OrganizationId",
            table: "WorkspaceContextBindings",
            columns: new[] { "WorkspaceId", "OrganizationId" });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceRepositories_RepositoryId_OrganizationId",
            table: "WorkspaceRepositories",
            columns: new[] { "RepositoryId", "OrganizationId" });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceRepositories_WorkspaceId_CheckoutNameKey",
            table: "WorkspaceRepositories",
            columns: new[] { "WorkspaceId", "CheckoutNameKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceRepositories_WorkspaceId_OrganizationId",
            table: "WorkspaceRepositories",
            columns: new[] { "WorkspaceId", "OrganizationId" });

        migrationBuilder.CreateIndex(
            name: "IX_Workspaces_OrganizationId_Code",
            table: "Workspaces",
            columns: new[] { "OrganizationId", "Code" },
            unique: true);

        // Hand-written: scaffolding does not produce the seed, so carry it over when this baseline is regenerated.
        using Stream seed = typeof(EpicDbContext).Assembly.GetManifestResourceStream(
            "Epic.Database.Migrations.Migrations.WorkspaceSeed.sql")
            ?? throw new InvalidOperationException("Workspace seed is missing.");
        using var reader = new StreamReader(seed);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ConceptFields");

        migrationBuilder.DropTable(
            name: "ConceptRelationships");

        migrationBuilder.DropTable(
            name: "ConfigurationSpecs");

        migrationBuilder.DropTable(
            name: "FindingCommentPublications");

        migrationBuilder.DropTable(
            name: "FindingDisplayNumbers");

        migrationBuilder.DropTable(
            name: "FindingNotes");

        migrationBuilder.DropTable(
            name: "FindingRegistrationReceipts");

        migrationBuilder.DropTable(
            name: "FlagDecisions");

        migrationBuilder.DropTable(
            name: "FlagDisplayNumbers");

        migrationBuilder.DropTable(
            name: "IndexDocumentPayloads");

        migrationBuilder.DropTable(
            name: "IndexDossierPageLinks");

        migrationBuilder.DropTable(
            name: "IndexDossierSources");

        migrationBuilder.DropTable(
            name: "IndexStatementRevisions");

        migrationBuilder.DropTable(
            name: "IndexSummaryRequests");

        migrationBuilder.DropTable(
            name: "IndexUploadReceipts");

        migrationBuilder.DropTable(
            name: "RepositoryRemotes");

        migrationBuilder.DropTable(
            name: "SettingsDocuments");

        migrationBuilder.DropTable(
            name: "WorkspaceContextBindings");

        migrationBuilder.DropTable(
            name: "WorkspacePullRequestReviews");

        migrationBuilder.DropTable(
            name: "WorkspaceRepositories");

        migrationBuilder.DropTable(
            name: "Concepts");

        migrationBuilder.DropTable(
            name: "Findings");

        migrationBuilder.DropTable(
            name: "Flags");

        migrationBuilder.DropTable(
            name: "IndexDossierRevisions");

        migrationBuilder.DropTable(
            name: "IndexDocuments");

        migrationBuilder.DropTable(
            name: "ProviderConnections");

        migrationBuilder.DropTable(
            name: "Repositories");

        migrationBuilder.DropTable(
            name: "Workspaces");

        migrationBuilder.DropTable(
            name: "BoundedContexts");

        migrationBuilder.DropTable(
            name: "ContentRevisions");

        migrationBuilder.DropTable(
            name: "PullRequests");

        migrationBuilder.DropTable(
            name: "IndexRecordingRevisions");

        migrationBuilder.DropTable(
            name: "IndexFolders");

        migrationBuilder.DropTable(
            name: "IndexRecordings");

        migrationBuilder.DropTable(
            name: "IndexDossiers");

        migrationBuilder.DropTable(
            name: "Indexes");
    }
}
