# Workspace isolation

- Browser launchers forward `MCP_ALLOWED_WORKSPACES` without changing its value. An absent value permits all workspaces; an empty value permits none.
- The child host enforces the forwarded policy. A caller-supplied workspace identity cannot widen it.
- Browser launchers forward `EPIC_GITHUB_TOKEN` and `EPIC_ADO_PAT` so selected providers receive the operator's configured credentials.
- Replacing or deleting a context binding requires access to its existing workspace. The adapter checks this inside the write transaction.
- A new visible chat exception may preserve an existing hidden project default. Initializing a missing project default remains atomic with the chat link.
- Visible bindings remain editable and removable. Denied operations preserve both chat and project bindings.

| Verification | Coverage |
| --- | --- |
| [Launcher tests](../../src/web-app/tests/browser-launcher.test.ts) | Explicit environment forwarding, including empty restrictions |
| [Workspace context contracts](../Epic.ContractTests/WorkspaceContextTests.cs) | Hidden thread/project bindings, visible edits and inherited defaults |
| [Workspace access contracts](../Epic.ContractTests/WorkspaceAccessTests.cs) | Hidden binding reads and mutations alongside visible context creation |
| [Browser process checks](../Epic.Process.Tests/WorkspaceAccessTests.cs) | Effective workspace restrictions in the launched host |

## Sources

- [Browser launcher](../../scripts/browser/start-mcp-app.mjs)
- [Workspace policy](../../src/Epic.Workspace.Contracts/WorkspaceAccess.cs)
- [Binding storage](../../src/Epic.Workspace.Data.Sql/SqliteWorkspaceContextStorageService.cs)
