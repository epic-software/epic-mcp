# Workspace module

- Workspace setup, repository selection and domain-definition editing belong to this module.
- Keep feature contracts and use cases inside the module so unrelated features do not depend on editor vocabulary.
- Keep the registered workspace aggregate in Epic.Domain.Labs. Its code, name and repository assignments identify the workspace independently of edited definitions.

| Boundary | Location | Constraint |
| --- | --- | --- |
| Definition invariants | Definitions/Domain | BoundedContext owns definitions, fields and the relationship graph. It admits changes before persistence runs. |
| Use cases | Definitions/DefinitionService.cs and WorkspaceRegistration.cs | Coordinate domain operations through module-owned ports. No EF, SQLite, MCP or filesystem calls. |
| Persistence and filesystem ports | Definitions/IDefinitionStore.cs, IWorkspaceRegistrationStore.cs and RepositoryFolders.cs | Keep transaction and platform details outside use cases. |
| Provider adapters | Persistence | Bind the ports to EF, SQLite and the host filesystem. Commit one bounded context's changes together. |
| MCP adapter | WorkspaceTools.cs | Authorize calls, translate failures and project the feature contracts. |

- DefinitionSchema in Epic.Infra.Sql owns the authoritative table mappings. Migrations use those mappings without loading this module's private types. DefinitionDbContext reuses them for the module adapter.
- Preserve the existing tables, IDs, optimistic versions and JSON field names when changing the internal code structure.
- Rejected member creation must leave no orphan definition. Containment must reject cycles, multiple entity owners and invalid classification changes. Field edits must preserve definition ownership.
- Show the persisted workspace code in navigation. An empty or unselected catalog keeps the generic workspace label.

## External pull requests

- RepositoryPullRequests coordinates provider browsing and local admission through module-owned ports. Keep EF, Git, credentials and Azure DevOps calls in adapters.
- Resolve project and repository from each registered checkout's origin, independent of its local name and short key. Support Azure DevOps HTTPS, modern SSH and legacy visualstudio.com HTTPS origins. Require a .git directory or worktree marker so Git cannot inherit a parent repository. Close the child's standard input and bound Git discovery to ten seconds.
- Read all provider statuses and all pages without saving browsed requests. The repository page has no Finding payload, query or permission dependency.
- Choosing Review re-reads and persists only the selected request's metadata under its registered repository. Repeated imports retain one local identity. Other requests stay external. This operation does not change the working branch or files.
- EPIC_ADO_PAT comes from the host process environment. Never store or send it to the browser. If Settings specifies an organization, reject origins belonging to another organization.
- Scope checkout reads and imports to the same local organization used by setup. Failures and cancellation must not create local requests. Keep access errors per repository and never present stale local observations as a successful external list.
- workspace_review_catalog and workspace_pull_request_detail require workspace.read. workspace_pull_request_review requires workspace.write. All remain app-only tools.
- Gate detail access on local review membership before contacting Azure DevOps. Detail reads make no local writes. Keep provider evidence separate from local review authority.
- Reuse PullRequestObservations to stage the domain aggregate for both explicit review admission and Finding registration. The caller owns the transaction and commit.
- Read paged changed files and text diff counts from the latest iteration against its common commit. Request at most 10 file diffs at a time to stay within the Azure DevOps API limit. Count paired replacements once as modified and preserve unmatched added or removed lines. If Azure DevOps rejects a batch because a path is unavailable at the requested commits, retry the files individually. Keep unavailable files in the detail with null line counts.

## Work item reports for the agent

- `open_work_item` is an agent-visible read function. It requires `workspace.read` and a positive work item ID.
- Contract change: `open_work_item` replaces `workspace_work_item_read`. The old tool name is removed.
- Resolve the organization from Settings and the access token from `EPIC_ADO_PAT`. Fetch the complete related item and test case context through the connector, then render it with MarkdownWriter in memory. Return Markdown, the root title, its source URL and the shared dossier template.
- Missing settings, missing credentials and failed provider access return a tool error without partial source evidence. Forward cancellation to the source. Reading source evidence creates no Index document.
- The calling agent authors the dossier, selects an existing destination through `index_catalog` and saves it through `index_work_item_dossier_save`. Both modules must be selected for this workflow. They retain separate assembly and persistence boundaries.
- [Index owns dossier document admission and format verification](../Epic.Labs.Index/README.md#work-item-dossier-documents).

## Agent tool selection

- Advertise intent through tool names, titles, descriptions and the MCP initialization instructions. Select the Workspace module to include the routing guidance.
- `create_workspace` owns requests to open, init, initialize, create or start an Epic workspace. It opens a fresh setup draft even when a workspace already exists. It is visible to the calling agent and application and owns the native thread entry point.
- Keep `workspace_open` visible only to the application for resuming an existing workspace. The SPA launcher retains that operation.
- `open_work_item` owns requests to open, read, show or inspect an Azure DevOps work item or workitem. It reads context for the agent and starts the existing dossier workflow.
- Update the registered build and reconnect the MCP client after metadata changes. Metadata guides model selection; protocol checks do not measure model selection accuracy.

| Example request | Expected tool |
| --- | --- |
| I want to open an Epic workspace | `create_workspace` |
| Init Epic workspace | `create_workspace` |
| Initialize an Epic workspace | `create_workspace` |
| Create an Epic workspace | `create_workspace` |
| Open workitem 42 in Azure DevOps | `open_work_item` |
| Show Azure DevOps work item 42 | `open_work_item` |
| Resume the selected workspace from the application | `workspace_open` |

- `WorkspaceAppTests.PublishedModule_AdvertisesViewAndReturnsTextToClientsWithoutApps` verifies initialization instructions, the renamed tool, application visibility and the setup thread entry point.
- `WorkspaceAppTests.Setup_OpensOnFirstLaunchAndOnRequestAndPersistsSelectedFoldersAtomically` verifies fresh setup drafts with an empty or populated catalog.
- `WorkItemIndexTests.AgentWorkflow_AdvertisesFunctionsReadsEvidenceAndPersistsDossierAsDocumentBody` and `AgentWorkflow_EnforcesEachPermissionWithoutSavingADocument` verify the renamed function over MCP and retain the dossier workflow and permission checks.
- `scripts/Test-EpicMcp.mjs` checks these instructions and entry points before an updated build is selected.
- `scripts/Trace-WorkspaceMcp.mjs` records both agent entry tool names alongside application operations so selection can be checked without logging request arguments.

## Sources

- [Pull request use case tests](../../tests/Epic.UnitTests/RepositoryPullRequestTests.cs)
- [Azure DevOps address and pagination tests](../../tests/Epic.UnitTests/AdoPullRequestTests.cs)
- [Git origin adapter tests](../../tests/Epic.ContractTests/AdoPullRequestSourceTests.cs)
- [Local review admission tests](../../tests/Epic.ContractTests/RepositoryPullRequestPersistenceTests.cs)
- [Azure DevOps pull request list contract](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-requests/get-pull-requests?view=azure-devops-rest-7.1)
- [Definition invariant tests](../../tests/Epic.UnitTests/DefinitionTests.cs)
- [Module boundary checks](../../tests/Epic.Architecture.Tests/LayeringTests.cs)
- [Workspace process tests](../../tests/Epic.Architecture.Tests/WorkspaceAppTests.cs)
- [SPA appearance and behavior](../web-app/README.md)
- [Agent work item function and failure checks](../../tests/Epic.UnitTests/WorkItemToolTests.cs)
- [MCP dossier workflow and persistence checks](../../tests/Epic.ContractTests/WorkItemIndexTests.cs)
- [OpenAI tool metadata guidance](https://developers.openai.com/plugins/guides/optimize-metadata)
- [OpenAI MCP initialization instructions](https://developers.openai.com/plugins/build/mcp-server)
