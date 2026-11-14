namespace Epic.Architecture.Tests;

/// <summary>
/// Expected wire names are independent literals; module descriptors are checked against them.
/// </summary>
internal static class CompositionCases
{
    internal static readonly IReadOnlyDictionary<string, string[]> Tools = new Dictionary<string, string[]>
    {
        ["workspace"] = ["settings_pages_list", "settings_page_get", "settings_page_save", "workspace_open", "create_workspace", "workspace_context_resolve", "workspace_context_link", "workspace_context_unlink", "open_work_item", "workspace_browse_folders", "workspace_launch", "repository_changes_list", "repository_changes_patch", "repository_commits_list"],
        ["workspace-catalog"] = ["workspace_catalog"],
        ["domain-driven-design"] = ["domain_driven_design_model_get", "domain_driven_design_context_create", "domain_driven_design_context_update", "domain_driven_design_concept_create", "domain_driven_design_concept_update", "domain_driven_design_field_create", "domain_driven_design_field_update", "domain_driven_design_field_delete", "domain_driven_design_member_create", "domain_driven_design_relationship_save", "domain_driven_design_relationship_delete"],
        ["reviews"] = ["reviews_catalog", "findings_register", "findings_get", "findings_query", "flags_register", "reviews_list", "reviews_pull_request_review", "reviews_pull_request_detail",
            "workspace_findings_list", "workspace_flag_decide", "reviews_finding_detail", "reviews_flag_detail", "reviews_finding_comment_post"],
        ["index"] = ["index_open", "index_catalog", "index_document_read", "index_create", "index_folder_create", "index_upload",
            "index_document_summary_read", "index_document_summary_save", "index_document_summary_request", "index_document_summary_status",
            "index_dossier_list", "index_dossier_read", "index_dossier_page_read", "index_dossier_source_read", "index_dossier_activity",
            "index_dossier_edit", "index_dossier_upload", "index_dossier_save"]
    };
    internal static readonly IReadOnlyDictionary<string, string[]> Actions = new Dictionary<string, string[]>
    {
        ["workspace"] = [],
        ["workspace-catalog"] = [],
        ["domain-driven-design"] = [],
        ["reviews"] = ["reviews.register", "reviews.read", "reviews.query"],
        ["index"] = []
    };
    internal static readonly IReadOnlyDictionary<string, string> Assemblies = new Dictionary<string, string>
    {
        ["workspace"] = "Epic.Modules.Workspace",
        ["workspace-catalog"] = "Epic.Modules.WorkspaceCatalog",
        ["domain-driven-design"] = "Epic.Modules.DomainDrivenDesign",
        ["reviews"] = "Epic.Reviews",
        ["index"] = "Epic.Modules.Index"
    };
    internal static readonly IReadOnlyDictionary<string, string[]> Resources = new Dictionary<string, string[]>
    {
        ["workspace"] = ["workspace_app", "workspace_diagram_renderer"],
        ["workspace-catalog"] = [],
        ["domain-driven-design"] = [],
        ["reviews"] = ["findings_recent"],
        ["index"] = ["index_app", "index_diagram_renderer"]
    };
    internal static Dictionary<string, object?> ValidArguments(string tool) => tool switch
    {
        "reviews_catalog" => new() { ["workspaceId"] = new Guid("10000000-0000-0000-0000-000000000001") },
        "findings_register" => new() { ["request"] = new { operationKey = "operation-29", title = "Title 31", shortDescription = "Description 43", ownerReference = "owner-17", repositoryId = new Guid("10000000-0000-0000-0000-000000000001"), repositoryKey = "repo-19", revisionId = "revision-23", evidenceSchemaVersion = 1, severity = "High", reportBase64 = "" } },
        "index_open" => new(),
        _ => throw new ArgumentOutOfRangeException(nameof(tool))
    };
}
