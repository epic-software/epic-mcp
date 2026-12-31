# Provider access

Local workspace and Git operations do not need a provider token. For hosted reviews or work-item access, configure only the provider you need. Set the token in the environment of the Epic host and restart your client. Keep credentials out of repository files, logs, and issue reports.

## Azure DevOps personal access token

Create an organization-scoped PAT under **User settings > Personal access tokens > New Token**. Grant **Work Items (Read)** for work item reports and **Code (Read)** for pull requests. Comment writes need **Code (Read & write)**. See [Microsoft's PAT setup](https://learn.microsoft.com/en-us/azure/devops/organizations/accounts/use-personal-access-tokens-to-authenticate?view=azure-devops).

Supply the PAT as `EPIC_ADO_PAT` through [terminal setup on Windows or Linux](#terminal-setup-on-windows-and-linux) or the [macOS Keychain launcher](secure-pat.md).

Set your organization URL, `https://dev.azure.com/<organization>`, under **Settings > Azure DevOps** in Workspace before fetching work items.

## GitHub connector

Create a [GitHub token](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens) with access to the repositories you want to review. It needs read access to pull requests, contents, commit statuses and checks. Comment writes need pull request write access. Opening an issue from a Finding needs issue write access.

Supply the token as `EPIC_GITHUB_TOKEN`. See [terminal setup on Windows or Linux](#terminal-setup-on-windows-and-linux) or the [macOS Keychain launcher](secure-pat.md).

Reviews selects the provider from each repository's Git origin. The connector supports `github.com`. It does not support GitHub Enterprise Server endpoints.

## Terminal setup on Windows and Linux

Start with an existing local Epic stdio registration. Remove any literal token from it. These prompts work for a client you launch from the same terminal. They cannot update an already running client or a desktop app opened separately. For other clients, check [your client’s setup](install/README.md#connect-your-agent) and use its supported secret or environment settings.

If you used the old Windows or Linux launcher, restore the original host `command` and `args` first. Keep `EPIC_DATABASE`, `MCP_MODULES` and other non-secret settings. The old launcher overwrites the token you enter below with the stored token.

On Windows, changing the command leaves SecretStore settings unchanged. If you disabled password protection for Epic, check `Get-SecretStoreConfiguration` and [restore password authentication](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.secretstore/set-secretstoreconfiguration#-authentication) with `Set-SecretStoreConfiguration -Authentication Password -Interaction Prompt`. This affects the whole vault.

### Choose your client

**[Codex CLI](install/codex.md)** — Run `codex mcp list` to find your server name. In `~/.codex/config.toml`, edit the existing server table (usually `[mcp_servers.epic]`). Add this line alongside `command`, before any `[mcp_servers.<server-name>.env]` table. If `env_vars` already exists, append the name to that list. [Codex forwards variables by name](https://developers.openai.com/codex/mcp/#configure-with-configtoml).

```toml
env_vars = ["EPIC_ADO_PAT"]
```

**[Claude Code CLI](install/claude-code.md)** — Skip the Codex table and replace `codex --no-daemon` with `claude` in the launch block below. The local server inherits the variable from the terminal. Keep the token out of `claude mcp add --env`, which saves the value in the registration.

### Launch the client

For GitHub, replace `EPIC_ADO_PAT` with `EPIC_GITHUB_TOKEN` in the registration and launch block. Use a fresh, trusted terminal because the client and its child processes can access the variable. Enter the token only at the masked prompt.

Codex’s shared background server keeps the environment it started with. Use [`--no-daemon`](https://learn.chatgpt.com/docs/developer-commands?surface=cli) so each launch uses the token and scopes from this terminal without leaving them in a shared server.

**Windows (PowerShell 7.1+)**

```powershell
try {
    $env:EPIC_ADO_PAT = Read-Host 'Provider token' -MaskInput
    if ($env:EPIC_ADO_PAT) { codex --no-daemon }
} finally {
    Remove-Item Env:EPIC_ADO_PAT -ErrorAction SilentlyContinue
}
```

**Linux (Bash)**

```bash
(
    set +x
    IFS= read -r -s -p 'Provider token: ' EPIC_ADO_PAT || exit 1
    printf '\n'
    if [[ -n "$EPIC_ADO_PAT" ]]; then
        export EPIC_ADO_PAT
        codex --no-daemon
    fi
)
```

Repeat the launch for each session. The token stays out of shell history and configuration files.

## Verify provider access

Ask the client to make a read-only request through Epic for data that requires authentication.

- **Pull requests (Azure DevOps or GitHub)** — With Reviews enabled, call `workspace_catalog` for the `workspaceId`, then `reviews_catalog` with that ID. Check for a known open pull request in a registered private repository and inspect any `loadError`. Listing local workspaces alone does not verify authentication.
- **Azure DevOps work item reports** — With **Work Items (Read)**, call `workspace_work_item_read` with the `workItemId` of a known private work item. Check its title.

## Provider credential scopes

Workspace owns provider access for the host. Pull requests, repositories, comments, issues and Azure DevOps work item reports use the host grant. Repository candidate listing, link resolution, Designer hosted reads and hosted Flag verification use the workspace grant. A workspace grant sends a token only to an endpoint you approve for that workspace. Set `EPIC_PROVIDER_CREDENTIAL_SCOPES` to a comma-separated list of `workspace-id=endpoint` entries.

```powershell
$env:EPIC_PROVIDER_CREDENTIAL_SCOPES = '<workspace-id>=https://github.com,<workspace-id>=https://dev.azure.com/<organization>'
```

In Bash, use the same value with `export`.

```bash
export EPIC_PROVIDER_CREDENTIAL_SCOPES='<workspace-id>=https://github.com,<workspace-id>=https://dev.azure.com/<organization>'
```

For private repository discovery, set the scopes in the same terminal before launching the client. With Codex CLI, append `EPIC_PROVIDER_CREDENTIAL_SCOPES` to the server’s existing `env_vars` list so Epic receives both settings. For example, a GitHub registration can use this list.

```toml
env_vars = ["EPIC_GITHUB_TOKEN", "EPIC_PROVIDER_CREDENTIAL_SCOPES"]
```

The endpoint is `https://github.com` or an Azure DevOps Services organization. Get the workspace ID from `workspace_catalog` in Reviews or `designer_workspace_list` in Designer. An approved GitHub endpoint gets `EPIC_GITHUB_TOKEN` and an approved Azure DevOps endpoint gets `EPIC_ADO_PAT`, so an approval covers every repository that token can read. The host does not start with an entry in another form, whichever modules are selected. The host log then names the variable and the position of the entry, never its value.

Workspace reads use public access when approval or a token is absent. A private repository then looks the same as one that does not exist, and a Flag can retain its SHA and branch without a hosted identity. A configured token containing a control or non-ASCII character fails validation under either grant. A 401 or 403 that refuses an approved token is reported as unavailable evidence. [Credential scope checks](../tests/Epic.ContractTests/DesignerProviderTests.cs)

Repositories > Overview lists repositories from the workspace's registered connections and excludes tracked repositories. Each connection reports its own failure. GitHub listing requires a workspace-approved credential to enumerate repositories visible to its account. A public GitHub repository can still be resolved directly by HTTPS URL. Azure DevOps lists from the registered organization endpoint. Provider credentials read metadata. Git uses the operator's Git sign-in for the actual clone and pull request fetch.

Database preparation scopes each retained endpoint to the workspaces with a hosted checkout, Designer source, or work-item reference using it. Endpoints without a recorded use retain their IDs. Register the same endpoint again in each workspace that needs it. [Workspace migration coverage](../tests/Epic.ContractTests/WorkspaceStorageContractTests.cs)

The connector factories now take a provider transport and an `IProviderCredentials` policy. A custom .NET host that previously passed a token delegate can register the Workspace policy with its own lookup. The policy still checks each workspace approval and issues credentials for the correct grant.

```csharp
services.AddSingleton<IProviderCredentials>(_ =>
    new ProviderCredentials(approvedWorkspaceEndpoints, variable => credentialStore.Read(variable)));
```

`ProviderCredentials` lives in `Epic.Workspace.Data.Providers`. The lookup receives `EPIC_GITHUB_TOKEN` or `EPIC_ADO_PAT` by setting name. Compose Workspace to register the transports and connector services.

## Deadlines and retries

Both providers use the same limits so a transient outage has a bounded cost. Each provider has one pipeline shared by Reviews, work-item access and hosted reads.

| Rule | GitHub | Azure DevOps |
| --- | --- | --- |
| Requests eligible for retry | GET and GraphQL queries | Raw REST and SDK GET |
| Transient failures | Network faults, attempt timeouts, HTTP 408, 429, 502, 503, 504, and 403 with a throttling header | Network faults, attempt timeouts, HTTP 408, 429, 502, 503, 504 |
| Attempts and delay | Up to 3 attempts. Respect `Retry-After`, the primary quota reset, or GitHub’s one-minute minimum for secondary throttles without a wait header. Return waits over 5 seconds immediately. Other transient faults use 250 ms and 500 ms with jitter. | Up to 3 attempts. Honor `Retry-After` up to 5 seconds and report longer waits with the failed response. Other transient faults use 250 ms and 500 ms with jitter. |
| Budget | 30 seconds per attempt. Reviews calls have 100 seconds and hosted reads have 10 seconds, including response bodies. | Same. Work item reports also have 100 seconds. |

- A retry stops if its wait would exhaust the budget. The caller can cancel earlier. Flag verification retains its five-second budget.
- Comment and issue writes go out once. Azure DevOps SDK POST reads, including diff batches, also go out once. A failed write can have completed at the provider. Inspect the provider or reconcile the receipt before trying again.
- Provider activities record the HTTP method, route template, status, retry count when applicable and failure type. Workspace logs failed reads by provider, route template and status when available. Diagnostics exclude credentials, concrete URLs, query strings and provider response text.
- The Azure DevOps transport leases SDK connections by admitted organization URL and credential fingerprint. It reads the current PAT while admitting the lease. A PAT rotation retires every connection using the old PAT across all organizations. An in-flight operation keeps its connection until it finishes.
- Each deadline covers body consumption, including Azure DevOps SDK buffering. A replay-safe read can retry an interrupted or stalled body within the same operation budget. Malformed JSON is an invalid response. Each GitHub Reviews operation shares one budget across pages and related requests.
- GitHub uses the status and headers of a throttled or transient read response even if its body is unreadable. A 503 with an advertised wait includes that delay in the failure message. [GitHub retry checks](../tests/Epic.Connectors.Tests/GitHubPullRequestTests.cs)
- Workspace owns and disposes both HTTP pipelines. Provider requests use explicit grants and a keyed primary handler factory (`ProviderEndpoint`). Host-wide HTTP client defaults apply only to other clients. This keeps credentials and replay policy at the provider boundary.

## Hosted commit verification

- Workspace verifies a full Git object ID for an authorized checkout with an unambiguous hosted binding. A checkout outside the host's scope or without a resolved binding yields an unavailable source before any Git or provider read. A malformed commit ID is rejected before either read.
- Configure [provider credential scopes](#provider-credential-scopes) for private repositories. Flag verification requires this approval even when the host already uses the token for pull request reviews.
- Reviews requires a verifier at composition. A local-only host explicitly registers the local-only verifier. Flag registration gives verification one five-second budget before acquiring the writer lock. On expiry, it saves the local branch and SHA. Caller cancellation stops registration, and a confirmed repository mismatch rejects it.
- Resolve the checkout's actual origin through its retained connection. An unsupported stored endpoint or origin yields an unavailable source. Compare the repository identity from provider metadata before checking the commit. A different identity yields a mismatch even if the same SHA exists there. A GitHub owner transfer can still verify when the native ID and connection match.
- Verify the exact SHA by native repository ID. HTTP 404 yields an absent commit match. A match requires HTTP 200 with the requested SHA. After a match or identity mismatch, Workspace samples the origin, checkout path and retained remote state again and discards the observation if any value changed. That check ends before the separate Flag write. Cancellation propagates to the caller.
- A successful read supplies the observed provider identity, canonical service endpoint and lowercase SHA. The optional GitHub commit HTML URL or Azure Repos remote URL must name that commit in the verified repository within the selected service path. Azure Repos can omit the project in its link. The retained link includes the project from the verified metadata to keep the repository unambiguous.
- Link a registered local checkout through `designer_checkout_bind` after registering its provider and hosted source. Designer checks current code access, then verifies that the checkout origin matches that source before storing the binding. Flag verification resolves only identity first, so a failed ref lookup cannot hide a mismatch. Raise a Flag in that checkout with the full reviewed SHA.
- Flag details use the URL retained at registration and open it through the host. The overview and detail keep the local branch and SHA when the optional hosted document cannot be read. The warning identifies the Flag and failure type so a damaged record can be traced. A Flag without a usable URL shows its existing repository label and plain-text SHA when recorded.

- Contract tests use controlled HTTP responses and synthetic credentials to pin request destinations, commit failure classifications and sanitized transport failures. The malformed URL case exercises decoding on a live JSON element. Disposal misuse stays outside the wire tests because the reader owns JSON lifetime. Live provider availability and credential issuance stay outside this suite. [Hosted commit contract tests](../tests/Epic.ContractTests/WorkspaceHostedCommitTests.cs)
- Unit tests exercise ambiguous bindings and unavailable inputs through owned ports, and pin the accepted SHA shapes, native identity and result invariants independently of provider support. [Checkout policy](../tests/Epic.UnitTests/WorkspaceHostedCommitVerifierTests.cs), [object IDs](../tests/Epic.UnitTests/GitObjectIdTests.cs), [native repository identity](../tests/Epic.Domain.Tests/RepositoryIdentityTests.cs), [verification results](../tests/Epic.UnitTests/HostedCommitVerificationTests.cs)


## Sources

- [Provider architecture checks](../tests/Epic.Architecture.Tests/LayeringTests.cs)
- [Provider pipeline behavior](../tests/Epic.Connectors.Tests/ProviderResilienceTests.cs)
- [Azure DevOps connection lifetime](../tests/Epic.Connectors.Tests/AdoTransportTests.cs)
- [Credential grants](../tests/Epic.UnitTests/ProviderCredentialsTests.cs)
- [GitHub transport grant and origin checks](../tests/Epic.Connectors.Tests/GitHubConnectorTests.cs)
