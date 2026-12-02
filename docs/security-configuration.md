# Deployment safeguards

Start with the [security policy](../SECURITY.md) for private reporting.

## Host and UI

- Connect Epic’s stdio host only to trusted clients.
- If you enable the HTTP UI, bind it to a loopback HTTP URL and use an `MCP_UI_TOKEN` with at least 32 characters. Keep the token private. Review the security impact before exposing the UI through a proxy.
- Protect local SQLite files, backups, logs, and test fixtures. Keep real credentials and personal data out of support material.

## Limit host access

| Setting | Default | To restrict access |
| --- | --- | --- |
| `MCP_ALLOWED_ACTIONS` | All selected actions | Set a comma-separated allowlist. |
| `MCP_ALLOWED_WORKSPACES` | All workspaces in the database | Supply a comma-separated list of workspace IDs. An empty value allows none. |

Treat host configuration as the boundary. A workspace ID supplied by a client is not a permission check. Workspace restrictions do not isolate installation-wide settings or the DOMAIN model. Flag IDs and Finding operation keys are unique across the database; use random UUIDs to avoid guessable identities. See the [workspace access tests](../tests/Epic.ContractTests/WorkspaceAccessTests.cs).
