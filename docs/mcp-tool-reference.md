# MCP tool reference

These examples target [`v0.3.1-beta.18`](https://github.com/epic-software/epic-mcp/releases/tag/v0.3.1-beta.18). The default stable install (`v0.0.1`) uses `create_workspace` and `workspace_findings_list` in place of `workspace_create` and `reviews_findings_list`. It lacks `index_sources`. Run `tools/list` against your installed version.

## Update tool callers

- Discover the current module-prefixed names with `tools/list`. Use each tool's declared output schema for successful `structuredContent`. An error carries its message in the text content.
- Treat `_meta["epic/writeOutcome"]` as the write outcome. `Rejected` means the current attempt was refused. `NotCommitted` means this exact write was ruled out. `Unknown` means to retain the original identifiers and inputs and reconcile the same attempt.
- If the response is lost or the write outcome is missing, don't assume the write failed. Keep the original identifiers and inputs and check the outcome before attempting a different write.
- Workspace write errors may include `_meta["epic/reference"]` with the identifiers needed to check the original registration or context link.

```json
{
  "isError": true,
  "content": [{"type": "text", "text": "The upload may have completed. Check the same upload."}],
  "_meta": {"epic/writeOutcome": "Unknown"}
}
```

## Renamed tools

`reviews_findings_list` and `reviews_flag_decide` are for the Epic app. A client without MCP Apps support cannot list or call them. For a text-only agent querying findings, use `reviews_findings_query`.

| Previous name | Current name |
| --- | --- |
| `create_workspace` | `workspace_create` |
| `open_work_item` | `workspace_work_item_read` |
| `findings_register` | `reviews_finding_register` |
| `findings_get` | `reviews_finding_get` |
| `findings_query` | `reviews_findings_query` |
| `flags_register` | `reviews_flag_register` |
| `workspace_findings_list` | `reviews_findings_list` |
| `workspace_flag_decide` | `reviews_flag_decide` |
| `index_dossier_edit` | `index_dossier_draft_read` |
| `index_open` | `epic_open` with `module` set to `index` |

## Updated read responses

Use the workspace ID and index short key from `index_catalog` to call `index_sources`. The catalog supplies navigation metadata. Read folders and documents from the scoped response's `structuredContent`.

```json
{"name":"index_sources","arguments":{"workspaceId":"10000000-0000-0000-0000-000000000010","shortKey":"wire"}}
```

```json
{"structuredContent":{"folders":[{"id":"10000000-0000-0000-0000-000000000026","workspaceId":"10000000-0000-0000-0000-000000000010","indexKey":"wire","name":"Sources"}],"documents":[{"id":"d0c00001","folderId":"10000000-0000-0000-0000-000000000026","title":"Evidence","description":"","size":10,"originalFileName":"evidence.md"}]}}
```

In the Epic app, read suggestions from `repository_commits_list` under `structuredContent.commits`. The app passes a selected entry's full `sha` as `commit` with the `againstCommit` comparison.

```json
{"structuredContent":{"commits":[{"sha":"0123456789abcdef0123456789abcdef01234567","shortSha":"0123456","subject":"Update the API","author":"Alex Morgan","committedAt":"2026-12-01T10:00:00+01:00"}]}}
```
