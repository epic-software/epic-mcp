namespace Epic.Testing;

/// <summary>
/// Expected wire names are independent literals; module descriptors are checked against them.
/// </summary>
internal static class CompositionCases
{
    /// <summary>
    /// Lists the expected wire names by the module that owns them.
    /// </summary>
    /// <summary>
    /// Lists the exact tools expected from each composed module.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string[]> Tools = new Dictionary<string, string[]>
    {
        ["workspace"] = ["settings_pages_list", "settings_page_get", "settings_page_save", "epic_open", "workspace_open", "workspace_create", "workspace_context_resolve", "workspace_context_link", "workspace_context_link_app", "workspace_context_unlink", "workspace_remember", "workspace_work_item_read", "workspace_browse_folders", "workspace_launch", "repository_changes_list", "repository_changes_patch", "repository_commits_list", "workspace_repositories_list", "repository_worktrees_list", "workspace_repository_candidates_list", "workspace_repositories_sync", "workspace_repository_link", "workspace_repository_link_abandon", "repository_clone", "workspace_repository_adoption_preview", "workspace_repository_adopt", "repository_worktree_create", "repository_worktree_remove", "workspace_repository_delete"],
        ["workspace-catalog"] = ["workspace_catalog"],
        ["reviews"] = ["reviews_catalog", "reviews_finding_register", "reviews_finding_get", "reviews_findings_query", "reviews_flag_register", "reviews_list", "reviews_pull_request_review", "reviews_pull_request_detail", "reviews_pull_request_worktree",
            "reviews_findings_list", "reviews_flag_decide", "reviews_finding_detail", "reviews_flag_detail", "reviews_finding_comment_post",
            "reviews_finding_issue_target", "reviews_finding_issue_open"],
        ["index"] = ["index_catalog", "index_sources", "index_document_read", "index_create", "index_folder_create", "index_upload",
            "index_document_summary_read", "index_document_summary_save", "index_document_summary_request", "index_document_summary_status",
            "index_dossier_list", "index_dossier_read", "index_dossier_page_read", "index_dossier_source_read", "index_dossier_activity",
            "index_dossier_draft_read", "index_dossier_upload", "index_dossier_save", "index_read", "index_change",
            "index_fetch", "index_publish_preview", "index_publish",
            "index_local_copy_compare", "index_local_copy_fetch", "index_local_copy_publish"]
    };
    internal static readonly IReadOnlyDictionary<string, string[]> Actions = new Dictionary<string, string[]>
    {
        ["workspace"] = [],
        ["workspace-catalog"] = [],
        ["reviews"] = ["reviews.register", "reviews.read", "reviews.query"],
        ["index"] = []
    };
    internal static readonly IReadOnlyDictionary<string, string> Assemblies = new Dictionary<string, string>
    {
        ["workspace"] = "Epic.Modules.Workspace",
        ["workspace-catalog"] = "Epic.Modules.WorkspaceCatalog",
        ["reviews"] = "Epic.Reviews",
        ["index"] = "Epic.Modules.Index"
    };
    internal static readonly IReadOnlyDictionary<string, string[]> Resources = new Dictionary<string, string[]>
    {
        ["workspace"] = ["workspace_app", "workspace_diagram_renderer"],
        ["workspace-catalog"] = [],
        ["reviews"] = ["findings_recent", "reviews_retained"],
        ["index"] = ["index_document", "index_dossier"]
    };
    internal static readonly IReadOnlyDictionary<string, string[]> Prompts = new Dictionary<string, string[]>
    {
        ["workspace"] = [],
        ["workspace-catalog"] = [],
        ["reviews"] = ["reviews_review_pull_request"],
        ["index"] = ["index_summarize_document", "index_author_dossier"]
    };
    internal static Dictionary<string, object?> ValidArguments(string tool) => tool switch
    {
        "reviews_catalog" => new() { ["workspaceId"] = new Guid("10000000-0000-0000-0000-000000000001") },
        "reviews_finding_register" => new() { ["request"] = new { operationKey = "operation-29", title = "Title 31", shortDescription = "Description 43", ownerReference = "owner-17", repositoryId = new Guid("10000000-0000-0000-0000-000000000001"), repositoryKey = "repo-19", revisionId = "revision-23", evidenceSchemaVersion = 1, severity = "High", reportBase64 = "" } },
        "index_catalog" => new(),
        _ => throw new ArgumentOutOfRangeException(nameof(tool))
    };
}
