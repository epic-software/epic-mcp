# Deployment safeguards

Start with the [security policy](../SECURITY.md) for private reporting.

## Host and UI

- Connect Epic’s stdio host only to trusted clients.
- If you enable the HTTP UI, bind it to a loopback HTTP URL and use an `MCP_UI_TOKEN` with at least 32 characters. The UI binds only the loopback IP and port selected by `MCP_UI_URL`. Keep the token private. Review the security impact before exposing the UI through a proxy.
- Protect local SQLite files, backups, logs, and test fixtures. Keep real credentials and personal data out of support material. On Linux and macOS a database or backup that Epic creates is readable by its owner only. A database from an earlier release keeps its mode until the Linux installer runs again, which removes group and other access from it and from its backups. [Database policy](../tests/Epic.ContractTests/DatabaseConnectionPolicyTests.cs)

## Tools that write for you

- Tools declared for the app view alone, such as posting a pull request comment, opening an issue, deciding a Flag, registering folders and saving settings, are neither listed to nor callable by a client that did not declare MCP Apps support. Such a client hands every listed tool to the model. A client that does declare MCP Apps is trusted to keep these tools away from the model, as the extension requires. [Tool boundary](../tests/Epic.Process.Tests/WorkspaceAppTests.cs)
- `reviews.publish` covers every write to Azure DevOps or GitHub. Leave it out of `MCP_ALLOWED_ACTIONS` on a host that should never post.

## Registered checkouts

Register only folders you trust. Epic reads a checkout with Git and applies these limits to every read:

- Git does not receive the host's `EPIC_` and `MCP_` settings, which include provider tokens.
- A filter driver from the checkout's own configuration does not run. A driver from your user or system configuration, such as Git LFS after `git lfs install`, stays active. A checkout that configures a driver for itself, such as git-crypt, shows the stored content of the affected files.
- Signature display is off, so the signature program the checkout names does not start.

[Checkout hardening](../tests/Epic.ContractTests/GitCheckoutHardeningTests.cs)

## Limit host access

| Setting | Default | To restrict access |
| --- | --- | --- |
| `MCP_ALLOWED_ACTIONS` | All selected actions | Set a comma-separated allowlist. |
| `MCP_ALLOWED_WORKSPACES` | All workspaces in the database | Supply a comma-separated list of workspace IDs. An empty value allows none. |

Treat host configuration as the boundary. A workspace ID supplied by a client is not a permission check. Workspace restrictions do not isolate installation-wide settings or the DOMAIN model. Designer update IDs and Index dossier, page, revision, and upload IDs belong to one workspace. A matching retry can recover a receipt only in that workspace. Run the normal database preparation step before serving a database created by an earlier release. Workspace identity preparation rechecks migration history under the SQLite writer lock and only applies missing migrations, so a concurrent preparer cannot downgrade newer data. Flag IDs and Finding operation keys are unique across the database; use random UUIDs to avoid guessable identities. See the [workspace access tests](../tests/Epic.ContractTests/WorkspaceAccessTests.cs).

Workspace identity preparation checks the exact columns of every table it rebuilds. It refuses to proceed if a rebuilt table has an extra column, because the rebuild would discard that data. Use a database from a released schema when preparing this upgrade. For a database prepared against an earlier development revision of this migration, restore a pre-upgrade backup or recreate the database. [Index storage contracts](../tests/Epic.ContractTests/IndexStorageContractTests.cs)

SQLite reserves each caller-supplied dossier revision ID once per workspace and requires the revision's workspace to match its dossier. The storage row keys keep pins independent when callers use the same IDs in different workspaces. [Index storage contracts](../tests/Epic.ContractTests/IndexStorageContractTests.cs)
