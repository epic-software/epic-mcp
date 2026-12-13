# Deployment safeguards

Start with the [security policy](../SECURITY.md) for private reporting.

## Host and UI

- Connect Epic’s stdio host only to trusted clients.
- If you enable the HTTP UI, bind it to a loopback HTTP URL and use an `MCP_UI_TOKEN` with at least 32 characters. The UI binds only the loopback IP and port selected by `MCP_UI_URL`. Keep the token private. Review the security impact before exposing the UI through a proxy.
- The HTTP UI answers only requests whose `Host` header is the loopback IP address and port it listens on, and whose `Origin` header, when a browser sends one, names that same address. Every other request gets `403` before the token is checked, which stops a page on another site from reaching the UI through DNS rebinding. Open the UI by its IP address (`http://127.0.0.1:<port>`); `localhost` is refused. A proxy in front of the UI must keep the `Host` header, or its requests are refused.
- Protect local SQLite files, backups, logs, and test fixtures. Keep real credentials and personal data out of support material. On Linux and macOS a database or backup that Epic creates is readable by its owner only. A database from an earlier release keeps its mode until the Linux installer runs again, which removes group and other access from it and from its backups. [Database policy](../tests/Epic.ContractTests/DatabaseConnectionPolicyTests.cs)

## Registered checkouts

Register only folders you trust. Epic applies these limits to Git operations on a checkout.

- Git does not receive the host's `EPIC_` and `MCP_` settings, which include provider tokens.
- A filter driver from the checkout's own configuration does not run. A driver from your user or system configuration, such as Git LFS after `git lfs install`, stays active. A checkout that configures a driver for itself, such as git-crypt, shows the stored content of the affected files.
- Signature display is off, so the signature program the checkout names does not start.

Epic uses your Git sign-in for cloning and review fetches. Git runs without prompts, checkout hooks, submodule recursion or provider tokens. Managed writes derive their paths from the workspace layout and reject links along the destination. Review fetches use the provider-resolved repository and ref and verify the fetched commit before creating a worktree.

[Checkout hardening](../tests/Epic.ContractTests/GitCheckoutHardeningTests.cs), [repository tool contracts](../tests/Epic.ContractTests/WorkspaceRepositoryWireTests.cs)

## Workspace folder

A workspace can have one folder in which Epic keeps its repositories. The folder is a setting of that workspace: the settings page `workspace.folder`. Reading it needs `workspace.read` and saving it needs `workspace.write`.

- The folder is the full path of a local folder below a drive or filesystem root, of at most 150 characters after host normalization. A network path, a device path and a root itself are refused. A drive letter that you mapped to a network share is accepted.
- The folder of one workspace cannot be the same as, inside or around the folder of another workspace. Epic checks the filesystem identities of the folders and their ancestors under the database writer lock, so alternate spellings on case-insensitive volumes cannot claim the same directory. The check counts every workspace in the database, and the refusal keeps other workspace identities private.
- Saving creates `repos` and `worktrees` in the folder. Repair resubmits the current folder when those directories are missing. Epic creates the folder itself only when its parent exists. Saving, replacing or clearing the folder moves nothing and deletes nothing on disk.
- A repository without a registered path is read at `repos/<checkout name>` in the folder. A registered path always wins. The folder cannot be cleared while the workspace has such a repository.
- A folder or a checkout name that fails these rules gives no path, even when it is already in the database. A changed database row therefore cannot point Epic at a network share.
- Repositories sync assigns clones discovered under the workspace's repositories directory. The overview runs sync when it opens or refreshes with workspace write permission. Adoption requires a verified matching origin. Replacement clones resolve the retained provider identity again before publishing. Folder changes wait for active checkout operations and unresolved deletion recovery.
- Deleting a managed repository releases its assignment and removes only its verified checkout and registered managed worktrees. Ignored files, local changes, unpushed commits, stashes, private refs such as Git notes, and outside worktrees can require a second confirmation. Initialized submodules are inspected for independent local history. Removal stops if Git metadata or filenames cannot be inspected reliably. Removing an individual worktree also requires confirmation if its detached tip has no surviving branch or tag. Resubmit the receipt supplied by the preview. Changed state requires a fresh receipt. Outside worktrees and unrelated folders stay on disk. A persisted quarantine record lets the host restore or finish a deletion after interruption. A missing or external checkout releases only the assignment. The original workspace retains the repository and its review history and can recover them by relinking. Upgrade preparation uses retained assignments to establish ownership and refuses repositories whose owner cannot be established.
- Managed checkout reads verify the workspace layout before invoking Git. Linked worktree reads also verify registration and Git metadata. A stale registration stays in the inventory so the host can report it, while filesystem changes can make the selection unavailable for status, patches and commits.
- Removing a missing worktree entry requires checkout permission, a managed main checkout, an unlocked registration Git considers stale, and confirmation of the Git metadata. The preview names a detached tip at risk when no branch, remote-tracking branch or tag contains it. A change to the metadata or that reachability requires fresh confirmation. Epic verifies the staged registration against the approval before recording the removal. Working files stay on disk, the staging area is discarded, and a returning folder can no longer open as a Git worktree. Lock an intermittently available worktree with `git worktree lock` before taking it offline.
- An authorized sync or checkout write restores interrupted staging or finishes approved cleanup. If Git has reused the name of a staged registration, Epic preserves both copies, allows unrelated worktree writes and reports `.git/epic-worktree-removal` in sync. Repository deletion waits for that journal to clear so it cannot discard the pending registration.
- A workspace outside `MCP_ALLOWED_WORKSPACES` is answered like an unknown workspace, for reading and for saving.

- Registration and Settings reserve workspace folders through the same policy. An active checkout lease or pending link or deletion recovery holds the layout until it settles. A workspace with managed checkouts needs a folder.
- Adoption uses the pinned provider identity when available. For a normal local registration without a saved remote, Epic verifies the original checkout's readable HTTPS or local origin against the managed clone. The overview checks eligibility on request and explains a refusal. Epic verifies the origins again before changing placement.
- Link records the verified repository before publishing a managed clone. Retry or Sync can finish the interrupted assignment only when directory identity and the sealed local Git configuration match the staged clone. A replaced or repointed checkout stays untouched. A clone discovered by URL needs provider verification before it can restore retained hosted history. New provider membership and the Link reservation commit together after verification. An expired staging attempt keeps its original layout until cleanup succeeds. To release the pending link, move the checkout out of the managed repositories folder and call `workspace_repository_link_abandon` with its workspace and name. The existing repository and its history remain available for relinking. Keep the workspace folder assigned until the pending link is finished or abandoned.

**Checkout contract changes.** Refresh worktree lists to obtain the case-preserving opaque IDs. Link candidates and operations now share a provider `sourceKey`. Clone-only Sync returns a verification requirement for retained hosted history, and pending links without configuration proof require explicit recovery.

[Folder rule](../tests/Epic.Domain.Tests/WorkspaceLayoutTests.cs), [folder setting](../tests/Epic.ContractTests/WorkspaceFolderTests.cs), [checkout paths](../tests/Epic.ContractTests/CheckoutPathReadBackTests.cs), [workspace access tests](../tests/Epic.ContractTests/WorkspaceAccessTests.cs)

## What a client is offered

- A tool made only for the app view is hidden from a client that did not declare MCP Apps support, and a call to it from such a client is refused. This keeps the tools that post a review comment or open an issue behind a button a person clicks. Do not rely on it as a permission check: restrict the actions with `MCP_ALLOWED_ACTIONS`.
- `workspace.checkout` permits clone, worktree creation and removal, and deletion of a present managed clone. Link and managed repository deletion also require `workspace.write`. Without `workspace.checkout`, `workspace.write` still allows folder settings, sync, adoption and release of external or missing checkouts. The repository and worktree removal tools require an MCP Apps client.
- `reviews.publish` covers every write to Azure DevOps or GitHub. Leave it out of `MCP_ALLOWED_ACTIONS` on a host that should never post.
- `index.share` covers every write to the indexes on a host in connected mode. It is checked after `index.write`. Leave it out of `MCP_ALLOWED_ACTIONS` on a PC that may read the host and should never write to it. Writes to the local indexes do not need it. An allowlist written before this action existed leaves it out, so add it to keep writing to the host.
- The scripts an app view loads are resources. A client without MCP Apps support is neither offered them nor allowed to read them.
- Arguments are checked against the schema a tool declares before the tool runs. A call with an undeclared argument, a missing required one, a wrong type or a value outside the declared set or range is refused, and the refusal never repeats the value.
- Text that Epic reads from a provider or an uploaded document (pull request text, review comments, work item fields, document content) is returned with a notice that it is source data and not an instruction. Treat that notice as a hint for the model, not as protection: a client decides what its model does with tool output.

## Publishing budget

Publishing to a provider (posting a review comment, opening an issue) draws on its own small budget on top of the general operation budget: six in a row, then one every ten seconds. When it is spent the call is refused with the time to wait, and nothing is published. The budget limits how fast a looping agent or a stuck view can write to GitHub or Azure DevOps; it is not configurable.

## Sharing budget

A write to the indexes on a host draws on a second small budget on top of the general operation budget: twenty in a row, then one every three seconds. When it is spent the call is refused with the time to wait, and nothing is stored or sent. A write to the local indexes does not draw on it. The budget limits how fast a looping agent can put documents where other people read them. It is not configurable.

[Sharing budget](../tests/Epic.UnitTests/SharingBudgetTests.cs)

## Telemetry

- Classified action failures expose a stable code, a failure classification, a message and any known write outcome. MCP exposes these fields under `_meta["epic/failure"]` and the loopback HTTP action returns them in its response body.
- The host writes JSON logs to standard error. Tool failures carry the tool name, JSON-RPC request ID, and caller-facing message. Failed writes also carry the outcome when available. When Epic classifies an exception, the local tool log keeps its cause. Early startup failures report up to eight inner causes and mask the configured GitHub, Azure DevOps, and HTTP UI tokens.
- Provider warnings use the operation or route template, duration, HTTP status, failure kind, exception type chain, request and socket errors, and a JSON path with unrecognized keys masked. They omit provider messages, bodies, request URLs, headers, and credentials.
- Git warnings report the command verb, duration, exit code, and reason. Set `Logging__LogLevel__Epic.Operations=Debug` to include up to 2,048 characters of Git standard error. That local text can include paths and remote names. Epic masks URL user information and keeps Git standard error out of exported traces.

Trace export is off by default. The host exports traces over OTLP only when the standard OpenTelemetry environment asks for it: `OTEL_TRACES_EXPORTER=otlp`, or an `OTEL_EXPORTER_OTLP_ENDPOINT` or `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT` while no other exporter is named. `OTEL_SDK_DISABLED=true` keeps it off. Spans carry tool names, provider operation names and route templates, status codes and timings; send them only to a collector you trust, and prefer one on the same machine. Logs keep going to standard error and are not exported.

## Connected mode

Local Epic can keep Index data on a host, next to the indexes in the local database. Two settings turn this on. Neither is a secret, and no setting holds a token.

| Setting | Meaning |
| --- | --- |
| `EPIC_HOSTED_URL` | The address of the host: `https://`, a host name and at most a port. When it is set, Epic runs in connected mode. When it is absent or empty, Epic runs standalone. |
| `EPIC_HOSTED_CLIENT_ID` | The client ID that the operator of the host issued for local Epic. Required with `EPIC_HOSTED_URL`. |

- An address that does not use HTTPS, that carries a path, a query or user information, or that comes without a client ID stops startup. Epic does not fall back to standalone mode, because that would store documents where the person did not ask for.
- The person signs in once, in a terminal on the PC: `Epic.Mcp.Host sign-in --host <address> --client-id <client ID>`. The browser opens the sign-in page of the host's authorization server; local Epic never sees a password and holds no client secret. `Epic.Mcp.Host sign-out` with the same options removes the sign-in from the PC. Sign-in is a command and not a tool, so a model cannot start one. A tool that needs a sign-in says so and names the command.
- The sign-in is the first secret that Epic stores itself. It is kept in the local application data of the person, in one file per host and client ID, encrypted with the data protection of the Windows account: another account on the PC and a copy of the file on another machine cannot read it, a program that runs as the same person can. On other operating systems Epic stores no sign-in, so connected mode works on Windows only for now.
- Before a sign-in, Epic checks what the host says about it: the sign-in metadata must come from the configured address and describe it, the authorization server must state the identifier that the host named, and every address must use TLS. The answer of the sign-in page is accepted only with the state of that sign-in, and its code is exchanged with a proof key (PKCE). Epic sends the sign-in to the token endpoint that passed these checks and to no other address, and a sign-in for one host is never used for another.
- In connected mode a read of an Index tool works on the host unless its call passes `storage: local`. A write must say where it goes: `storage: connected` for the host, where everyone who signs in reads what is stored, or `storage: local` for the PC. A write without it is refused and stores nothing, so a model shares no document by leaving an argument out. The rule checks the argument and not the intent: a write that names the host is guarded by `index.share`, by the sharing budget and by the approval that the client asks. Every result of these tools names the storage that answered. In a connected installation these tools declare that they reach outside the PC (the open-world hint), which is advice to a client and no protection. On the host, the six Index tools for the catalog, sources, index and folder creation, upload and document reading are carried out, and the Index tools for summaries and dossiers are refused with a message. Local Epic reads and writes its local Index tables only for a call that passes `storage: local`, which is what the Local indexes page of the Index view sends. Such a call asks nothing of the host and needs no sign-in. Switching modes moves no data, and nothing copies an index between the host and the PC. The other modules stay local.
- The host decides who the person is and what they may do. Local Epic sends what the person supplied and nothing that names the caller. `MCP_ALLOWED_ACTIONS` still applies first, on the PC.
- The access token of the signed-in person is sent to the configured address only. Epic follows no redirect, keeps no cookies and writes the token to no log, tool result or error message.
- An answer of the host is treated as untrusted input: it has a size limit and must have the expected form, and a message it carries is shortened to one line before a person or a model sees it. Document text from a host carries the same third-party notice as local document text.
- When the host cannot be reached, an Index tool that works on the host says so. It never answers from local data. A write whose answer is lost is reported with an unknown outcome and is never repeated by Epic itself; an upload can be repeated with the same upload ID.

[Host connection](../tests/Epic.UnitTests/Hosted/HostConnectionTests.cs), [settings](../tests/Epic.UnitTests/Hosted/HostedModeTests.cs), [sign-in](../tests/Epic.UnitTests/Hosted/HostSignInTests.cs), [sign-in metadata](../tests/Epic.UnitTests/Hosted/HostSignInDiscoveryTests.cs), [kept sign-in](../tests/Epic.UnitTests/Hosted/ProtectedHostTokenStoreTests.cs), [renewal](../tests/Epic.UnitTests/Hosted/CachedHostAccessTokensTests.cs), [Index API fixtures](../tests/Contracts/index-api/README.md), [tools in connected mode](../tests/Epic.ContractTests/ConnectedMode/ConnectedIndexToolTests.cs), [design](connected-mode-technical-design.md)

## Limit host access

| Setting | Default | To restrict access |
| --- | --- | --- |
| `MCP_ALLOWED_ACTIONS` | All selected actions | Set a comma-separated allowlist of actions declared by the selected modules or settings pages. Unknown actions stop startup. |
| `MCP_ALLOWED_WORKSPACES` | All workspaces in the database | Supply a comma-separated list of workspace IDs. An empty value allows none. |

Treat host configuration as the boundary. A workspace ID supplied by a client is not a permission check. Workspace restrictions do not isolate installation-wide settings or the DOMAIN model. Designer update IDs and Index dossier, page, revision, and upload IDs belong to one workspace. A matching retry can recover a receipt only in that workspace. Run the normal database preparation step before serving a database created by an earlier release. Workspace identity preparation rechecks migration history under the SQLite writer lock and only applies missing migrations, so a concurrent preparer cannot downgrade newer data. Flag IDs and Finding operation keys are unique across the database; use random UUIDs to avoid guessable identities. See the [workspace access tests](../tests/Epic.ContractTests/WorkspaceAccessTests.cs).

Workspace identity preparation checks the exact columns of every table it rebuilds. It refuses to proceed if a rebuilt table has an extra column, because the rebuild would discard that data. Use a database from a released schema when preparing this upgrade. For a database prepared against an earlier development revision of this migration, restore a pre-upgrade backup or recreate the database. [Index storage contracts](../tests/Epic.ContractTests/IndexStorageContractTests.cs)

SQLite reserves each caller-supplied dossier revision ID once per workspace and requires the revision's workspace to match its dossier. The storage row keys keep pins independent when callers use the same IDs in different workspaces. [Index storage contracts](../tests/Epic.ContractTests/IndexStorageContractTests.cs)
