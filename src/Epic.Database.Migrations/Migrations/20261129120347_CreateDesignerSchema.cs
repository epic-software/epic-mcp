using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261129120347_CreateDesignerSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DesignerDomains",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Purpose = table.Column<string>(type: "TEXT", nullable: false),
                Scope = table.Column<string>(type: "TEXT", nullable: false),
                Exclusions = table.Column<string>(type: "TEXT", nullable: false),
                Notes = table.Column<string>(type: "TEXT", nullable: false),
                ReviewStatus = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerDomains", x => x.Id);
                table.UniqueConstraint("AK_DesignerDomains_WorkspaceId_Id", x => new { x.WorkspaceId, x.Id });
                table.ForeignKey(
                    name: "FK_DesignerDomains_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerGitRepositorySources",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                ProviderConnectionId = table.Column<string>(type: "TEXT", nullable: false),
                Provider = table.Column<string>(type: "TEXT", nullable: false),
                ProviderOrganization = table.Column<string>(type: "TEXT", nullable: false),
                NativeRepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                RepositoryLocator = table.Column<string>(type: "TEXT", nullable: false),
                RepositoryName = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerGitRepositorySources", x => x.Id);
                table.UniqueConstraint("AK_DesignerGitRepositorySources_WorkspaceId_Id", x => new { x.WorkspaceId, x.Id });
                table.ForeignKey(
                    name: "FK_DesignerGitRepositorySources_ProviderConnections_ProviderConnectionId",
                    column: x => x.ProviderConnectionId,
                    principalTable: "ProviderConnections",
                    principalColumn: "ConnectionId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerGitRepositorySources_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerRequirements",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                Id = table.Column<string>(type: "TEXT", nullable: false),
                Description = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerRequirements", x => new { x.WorkspaceId, x.Id });
                table.ForeignKey(
                    name: "FK_DesignerRequirements_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerWorkItemReferences",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                Id = table.Column<string>(type: "TEXT", nullable: false),
                ProviderConnectionId = table.Column<string>(type: "TEXT", nullable: false),
                ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerWorkItemReferences", x => new { x.WorkspaceId, x.Id });
                table.ForeignKey(
                    name: "FK_DesignerWorkItemReferences_ProviderConnections_ProviderConnectionId",
                    column: x => x.ProviderConnectionId,
                    principalTable: "ProviderConnections",
                    principalColumn: "ConnectionId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerWorkItemReferences_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerConcepts",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                DomainId = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                Definition = table.Column<string>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", nullable: true),
                Notes = table.Column<string>(type: "TEXT", nullable: false),
                ReviewStatus = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerConcepts", x => x.Id);
                table.UniqueConstraint("AK_DesignerConcepts_DomainId_Id", x => new { x.DomainId, x.Id });
                table.ForeignKey(
                    name: "FK_DesignerConcepts_DesignerDomains_DomainId",
                    column: x => x.DomainId,
                    principalTable: "DesignerDomains",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerProcessFlows",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                DomainId = table.Column<string>(type: "TEXT", nullable: false),
                Id = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                ParentFlowId = table.Column<string>(type: "TEXT", nullable: true),
                Position = table.Column<int>(type: "INTEGER", nullable: true),
                StructureVersion = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerProcessFlows", x => new { x.WorkspaceId, x.DomainId, x.Id });
                table.CheckConstraint("CK_DesignerProcessFlows_Position", "(ParentFlowId IS NULL AND Position IS NULL) OR (ParentFlowId IS NOT NULL AND Position IS NOT NULL AND Position >= 0 AND ParentFlowId <> Id)");
                table.ForeignKey(
                    name: "FK_DesignerProcessFlows_DesignerDomains_WorkspaceId_DomainId",
                    columns: x => new { x.WorkspaceId, x.DomainId },
                    principalTable: "DesignerDomains",
                    principalColumns: new[] { "WorkspaceId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerProcessFlows_DesignerProcessFlows_WorkspaceId_DomainId_ParentFlowId",
                    columns: x => new { x.WorkspaceId, x.DomainId, x.ParentFlowId },
                    principalTable: "DesignerProcessFlows",
                    principalColumns: new[] { "WorkspaceId", "DomainId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerProcessFlows_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerRequirementWorkItems",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                RequirementId = table.Column<string>(type: "TEXT", nullable: false),
                WorkItemReferenceId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerRequirementWorkItems", x => new { x.WorkspaceId, x.RequirementId, x.WorkItemReferenceId });
                table.ForeignKey(
                    name: "FK_DesignerRequirementWorkItems_DesignerRequirements_WorkspaceId_RequirementId",
                    columns: x => new { x.WorkspaceId, x.RequirementId },
                    principalTable: "DesignerRequirements",
                    principalColumns: new[] { "WorkspaceId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerRequirementWorkItems_DesignerWorkItemReferences_WorkspaceId_WorkItemReferenceId",
                    columns: x => new { x.WorkspaceId, x.WorkItemReferenceId },
                    principalTable: "DesignerWorkItemReferences",
                    principalColumns: new[] { "WorkspaceId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerConceptRelationships",
            columns: table => new
            {
                DomainId = table.Column<string>(type: "TEXT", nullable: false),
                SourceId = table.Column<string>(type: "TEXT", nullable: false),
                Role = table.Column<string>(type: "TEXT", nullable: false),
                TargetId = table.Column<string>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerConceptRelationships", x => new { x.DomainId, x.SourceId, x.Role });
                table.CheckConstraint("CK_DesignerConceptRelationships_Kind", "Kind IN ('Contains','References')");
                table.ForeignKey(
                    name: "FK_DesignerConceptRelationships_DesignerConcepts_DomainId_SourceId",
                    columns: x => new { x.DomainId, x.SourceId },
                    principalTable: "DesignerConcepts",
                    principalColumns: new[] { "DomainId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerConceptRelationships_DesignerConcepts_DomainId_TargetId",
                    columns: x => new { x.DomainId, x.TargetId },
                    principalTable: "DesignerConcepts",
                    principalColumns: new[] { "DomainId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerFields",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                DomainId = table.Column<string>(type: "TEXT", nullable: false),
                ConceptId = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                DataType = table.Column<string>(type: "TEXT", nullable: false),
                Required = table.Column<bool>(type: "INTEGER", nullable: false),
                Notes = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerFields", x => x.Id);
                table.ForeignKey(
                    name: "FK_DesignerFields_DesignerConcepts_DomainId_ConceptId",
                    columns: x => new { x.DomainId, x.ConceptId },
                    principalTable: "DesignerConcepts",
                    principalColumns: new[] { "DomainId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerProcessSteps",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                Id = table.Column<string>(type: "TEXT", nullable: false),
                DomainId = table.Column<string>(type: "TEXT", nullable: false),
                ProcessFlowId = table.Column<string>(type: "TEXT", nullable: false),
                Label = table.Column<string>(type: "TEXT", nullable: false),
                Description = table.Column<string>(type: "TEXT", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                RetiredAtUtc = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerProcessSteps", x => new { x.WorkspaceId, x.Id });
                table.CheckConstraint("CK_DesignerProcessSteps_Position", "Position >= 0");
                table.ForeignKey(
                    name: "FK_DesignerProcessSteps_DesignerProcessFlows_WorkspaceId_DomainId_ProcessFlowId",
                    columns: x => new { x.WorkspaceId, x.DomainId, x.ProcessFlowId },
                    principalTable: "DesignerProcessFlows",
                    principalColumns: new[] { "WorkspaceId", "DomainId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerScenarios",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                DomainId = table.Column<string>(type: "TEXT", nullable: false),
                Id = table.Column<string>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Narrative = table.Column<string>(type: "TEXT", nullable: false),
                ProcessFlowId = table.Column<string>(type: "TEXT", nullable: true),
                Version = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerScenarios", x => new { x.WorkspaceId, x.DomainId, x.Id });
                table.ForeignKey(
                    name: "FK_DesignerScenarios_DesignerDomains_WorkspaceId_DomainId",
                    columns: x => new { x.WorkspaceId, x.DomainId },
                    principalTable: "DesignerDomains",
                    principalColumns: new[] { "WorkspaceId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerScenarios_DesignerProcessFlows_WorkspaceId_DomainId_ProcessFlowId",
                    columns: x => new { x.WorkspaceId, x.DomainId, x.ProcessFlowId },
                    principalTable: "DesignerProcessFlows",
                    principalColumns: new[] { "WorkspaceId", "DomainId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerScenarios_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerStepRequirements",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                StepId = table.Column<string>(type: "TEXT", nullable: false),
                RequirementId = table.Column<string>(type: "TEXT", nullable: false),
                UnlinkedAtUtc = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerStepRequirements", x => new { x.WorkspaceId, x.StepId, x.RequirementId });
                table.ForeignKey(
                    name: "FK_DesignerStepRequirements_DesignerProcessSteps_WorkspaceId_StepId",
                    columns: x => new { x.WorkspaceId, x.StepId },
                    principalTable: "DesignerProcessSteps",
                    principalColumns: new[] { "WorkspaceId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerStepRequirements_DesignerRequirements_WorkspaceId_RequirementId",
                    columns: x => new { x.WorkspaceId, x.RequirementId },
                    principalTable: "DesignerRequirements",
                    principalColumns: new[] { "WorkspaceId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerScenarioWorkItems",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                DomainId = table.Column<string>(type: "TEXT", nullable: false),
                ScenarioId = table.Column<string>(type: "TEXT", nullable: false),
                WorkItemReferenceId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerScenarioWorkItems", x => new { x.WorkspaceId, x.DomainId, x.ScenarioId, x.WorkItemReferenceId });
                table.ForeignKey(
                    name: "FK_DesignerScenarioWorkItems_DesignerScenarios_WorkspaceId_DomainId_ScenarioId",
                    columns: x => new { x.WorkspaceId, x.DomainId, x.ScenarioId },
                    principalTable: "DesignerScenarios",
                    principalColumns: new[] { "WorkspaceId", "DomainId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerScenarioWorkItems_DesignerWorkItemReferences_WorkspaceId_WorkItemReferenceId",
                    columns: x => new { x.WorkspaceId, x.WorkItemReferenceId },
                    principalTable: "DesignerWorkItemReferences",
                    principalColumns: new[] { "WorkspaceId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerImplementationUpdates",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                StepId = table.Column<string>(type: "TEXT", nullable: false),
                RequirementId = table.Column<string>(type: "TEXT", nullable: false),
                GitRepositorySourceId = table.Column<string>(type: "TEXT", nullable: false),
                RefName = table.Column<string>(type: "TEXT", nullable: false),
                ReviewedOrganization = table.Column<string>(type: "TEXT", nullable: false),
                ReviewedLocator = table.Column<string>(type: "TEXT", nullable: false),
                ReviewedRepositoryName = table.Column<string>(type: "TEXT", nullable: false),
                ReviewedRequirementDescription = table.Column<string>(type: "TEXT", nullable: false),
                ReviewedStepDescription = table.Column<string>(type: "TEXT", nullable: false),
                Assessment = table.Column<string>(type: "TEXT", nullable: false),
                Summary = table.Column<string>(type: "TEXT", nullable: false),
                Gaps = table.Column<string>(type: "TEXT", nullable: true),
                RecordedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                RecordedBy = table.Column<string>(type: "TEXT", nullable: false),
                Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                Fingerprint = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerImplementationUpdates", x => x.Id);
                table.UniqueConstraint("AK_DesignerImplementationUpdates_Id_GitRepositorySourceId", x => new { x.Id, x.GitRepositorySourceId });
                table.CheckConstraint("CK_DesignerImplementationUpdates_Assessment", "Assessment IN ('Implemented','Partial','NoImplementationFound')");
                table.CheckConstraint("CK_DesignerImplementationUpdates_Sequence", "Sequence > 0");
                table.ForeignKey(
                    name: "FK_DesignerImplementationUpdates_DesignerGitRepositorySources_WorkspaceId_GitRepositorySourceId",
                    columns: x => new { x.WorkspaceId, x.GitRepositorySourceId },
                    principalTable: "DesignerGitRepositorySources",
                    principalColumns: new[] { "WorkspaceId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerImplementationUpdates_DesignerStepRequirements_WorkspaceId_StepId_RequirementId",
                    columns: x => new { x.WorkspaceId, x.StepId, x.RequirementId },
                    principalTable: "DesignerStepRequirements",
                    principalColumns: new[] { "WorkspaceId", "StepId", "RequirementId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerGitSourceBaselines",
            columns: table => new
            {
                ImplementationUpdateId = table.Column<string>(type: "TEXT", nullable: false),
                GitRepositorySourceId = table.Column<string>(type: "TEXT", nullable: false),
                ScannedHeadCommit = table.Column<string>(type: "TEXT", nullable: false),
                ScannedAtUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerGitSourceBaselines", x => x.ImplementationUpdateId);
                table.UniqueConstraint("AK_DesignerGitSourceBaselines_ImplementationUpdateId_GitRepositorySourceId", x => new { x.ImplementationUpdateId, x.GitRepositorySourceId });
                table.ForeignKey(
                    name: "FK_DesignerGitSourceBaselines_DesignerImplementationUpdates_ImplementationUpdateId_GitRepositorySourceId",
                    columns: x => new { x.ImplementationUpdateId, x.GitRepositorySourceId },
                    principalTable: "DesignerImplementationUpdates",
                    principalColumns: new[] { "Id", "GitRepositorySourceId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DesignerCodeLocations",
            columns: table => new
            {
                ImplementationUpdateId = table.Column<string>(type: "TEXT", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                GitRepositorySourceId = table.Column<string>(type: "TEXT", nullable: false),
                RelativePath = table.Column<string>(type: "TEXT", nullable: false),
                StartLine = table.Column<int>(type: "INTEGER", nullable: false),
                EndLine = table.Column<int>(type: "INTEGER", nullable: false),
                Excerpt = table.Column<string>(type: "TEXT", nullable: false),
                LastChangedCommit = table.Column<string>(type: "TEXT", nullable: false),
                Explanation = table.Column<string>(type: "TEXT", nullable: false),
                ArchiveEntryPath = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerCodeLocations", x => new { x.ImplementationUpdateId, x.Position });
                table.CheckConstraint("CK_DesignerCodeLocations_Lines", "Position >= 0 AND StartLine >= 1 AND EndLine >= StartLine");
                table.ForeignKey(
                    name: "FK_DesignerCodeLocations_DesignerGitRepositorySources_GitRepositorySourceId",
                    column: x => x.GitRepositorySourceId,
                    principalTable: "DesignerGitRepositorySources",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DesignerCodeLocations_DesignerGitSourceBaselines_ImplementationUpdateId_GitRepositorySourceId",
                    columns: x => new { x.ImplementationUpdateId, x.GitRepositorySourceId },
                    principalTable: "DesignerGitSourceBaselines",
                    principalColumns: new[] { "ImplementationUpdateId", "GitRepositorySourceId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerCodeLocations_GitRepositorySourceId",
            table: "DesignerCodeLocations",
            column: "GitRepositorySourceId");

        migrationBuilder.CreateIndex(
            name: "IX_DesignerCodeLocations_ImplementationUpdateId_GitRepositorySourceId",
            table: "DesignerCodeLocations",
            columns: new[] { "ImplementationUpdateId", "GitRepositorySourceId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerCodeLocations_ImplementationUpdateId_RelativePath_ArchiveEntryPath_StartLine_EndLine",
            table: "DesignerCodeLocations",
            columns: new[] { "ImplementationUpdateId", "RelativePath", "ArchiveEntryPath", "StartLine", "EndLine" },
            unique: true,
            filter: "\"ArchiveEntryPath\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_DesignerCodeLocations_ImplementationUpdateId_RelativePath_StartLine_EndLine",
            table: "DesignerCodeLocations",
            columns: new[] { "ImplementationUpdateId", "RelativePath", "StartLine", "EndLine" },
            unique: true,
            filter: "\"ArchiveEntryPath\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_DesignerConceptRelationships_DomainId_TargetId",
            table: "DesignerConceptRelationships",
            columns: new[] { "DomainId", "TargetId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerConcepts_DomainId_Name",
            table: "DesignerConcepts",
            columns: new[] { "DomainId", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerDomains_WorkspaceId_Name",
            table: "DesignerDomains",
            columns: new[] { "WorkspaceId", "Name" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerFields_DomainId_ConceptId_Name",
            table: "DesignerFields",
            columns: new[] { "DomainId", "ConceptId", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerGitRepositorySources_ProviderConnectionId",
            table: "DesignerGitRepositorySources",
            column: "ProviderConnectionId");

        migrationBuilder.CreateIndex(
            name: "IX_DesignerGitRepositorySources_WorkspaceId_ProviderConnectionId_Provider_NativeRepositoryId",
            table: "DesignerGitRepositorySources",
            columns: new[] { "WorkspaceId", "ProviderConnectionId", "Provider", "NativeRepositoryId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerImplementationUpdates_WorkspaceId_GitRepositorySourceId",
            table: "DesignerImplementationUpdates",
            columns: new[] { "WorkspaceId", "GitRepositorySourceId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerImplementationUpdates_WorkspaceId_StepId_RequirementId_GitRepositorySourceId_RefName_Sequence",
            table: "DesignerImplementationUpdates",
            columns: new[] { "WorkspaceId", "StepId", "RequirementId", "GitRepositorySourceId", "RefName", "Sequence" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerProcessFlows_WorkspaceId_DomainId_ParentFlowId",
            table: "DesignerProcessFlows",
            columns: new[] { "WorkspaceId", "DomainId", "ParentFlowId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerProcessSteps_WorkspaceId_DomainId_ProcessFlowId",
            table: "DesignerProcessSteps",
            columns: new[] { "WorkspaceId", "DomainId", "ProcessFlowId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerRequirementWorkItems_WorkspaceId_WorkItemReferenceId",
            table: "DesignerRequirementWorkItems",
            columns: new[] { "WorkspaceId", "WorkItemReferenceId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerScenarios_WorkspaceId_DomainId_ProcessFlowId",
            table: "DesignerScenarios",
            columns: new[] { "WorkspaceId", "DomainId", "ProcessFlowId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerScenarioWorkItems_WorkspaceId_WorkItemReferenceId",
            table: "DesignerScenarioWorkItems",
            columns: new[] { "WorkspaceId", "WorkItemReferenceId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerStepRequirements_WorkspaceId_RequirementId",
            table: "DesignerStepRequirements",
            columns: new[] { "WorkspaceId", "RequirementId" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerWorkItemReferences_ProviderConnectionId",
            table: "DesignerWorkItemReferences",
            column: "ProviderConnectionId");

        migrationBuilder.CreateIndex(
            name: "IX_DesignerWorkItemReferences_WorkspaceId_ProviderConnectionId_ExternalId",
            table: "DesignerWorkItemReferences",
            columns: new[] { "WorkspaceId", "ProviderConnectionId", "ExternalId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The Designer migration cannot be downgraded. Restore a matching database backup.");
}
