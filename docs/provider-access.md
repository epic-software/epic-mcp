# Provider access

Local workspace and Git operations do not need a provider token. For hosted reviews or work-item access, configure only the provider you need. Set the token in the environment of the Epic host and restart your client. Keep credentials out of repository files, logs, and issue reports.

## Azure DevOps personal access token

Create an organization-scoped PAT under **User settings > Personal access tokens > New Token**. Grant **Work Items (Read)** for work item reports and **Code (Read)** for pull requests. Comment writes need **Code (Read & write)**. See [Microsoft's PAT setup](https://learn.microsoft.com/en-us/azure/devops/organizations/accounts/use-personal-access-tokens-to-authenticate?view=azure-devops).

```powershell
$env:EPIC_ADO_PAT = '<your-pat>'
```

In Bash or Zsh, use `export EPIC_ADO_PAT='<your-pat>'`.

Set your organization URL, `https://dev.azure.com/<organization>`, under **Settings > Azure DevOps** in Workspace before fetching work items.

## GitHub connector

Create a [GitHub token](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens) with access to the repositories you want to review. It needs read access to pull requests, contents, commit statuses and checks. Comment writes need pull request write access. Opening an issue from a Finding needs issue write access.

```powershell
$env:EPIC_GITHUB_TOKEN = '<your-token>'
```

In Bash or Zsh, use `export EPIC_GITHUB_TOKEN='<your-token>'`.

Many MCP clients store environment values in plain text. Prefer a trusted launching environment or your client’s credential store where available.

Reviews selects the provider from each repository's Git origin. The connector supports `github.com`. It does not support GitHub Enterprise Server endpoints.

## Provider credential scopes

Workspace owns the provider connections used for Designer's hosted reads and Reviews' hosted Flag verification. The host sends a token for these reads only to the provider endpoint you approve for that workspace. Set `EPIC_PROVIDER_CREDENTIAL_SCOPES` to a comma-separated list of `workspace-id=endpoint` entries.

```powershell
$env:EPIC_PROVIDER_CREDENTIAL_SCOPES = '<workspace-id>=https://github.com,<workspace-id>=https://dev.azure.com/<organization>'
```

The endpoint is `https://github.com` or an Azure DevOps Services organization. Get the workspace ID from `workspace_catalog` in Reviews or `designer_workspace_list` in Designer. An approved GitHub endpoint gets `EPIC_GITHUB_TOKEN` and an approved Azure DevOps endpoint gets `EPIC_ADO_PAT`, so an approval covers every repository that token can read. The host does not start with an entry in another form, whichever modules are selected. The host log then names the variable and the position of the entry, never its value.

Reads without an approval are anonymous. A private repository then looks the same as one that does not exist, and a Flag can retain its SHA and branch without a hosted identity. A provider that refuses an approved token, with 401 or 403, is reported as unavailable evidence. Every failed provider read is written to the host log with the provider host, the route and the status. See [credential scope checks](../tests/Epic.ContractTests/DesignerProviderTests.cs).

## Hosted commit verification

- Workspace verifies a full Git object ID for an authorized checkout with an unambiguous hosted binding. A checkout outside the host's scope or without a resolved binding yields an unavailable source before any Git or provider read. A malformed commit ID is rejected before either read.
- Configure [provider credential scopes](#provider-credential-scopes) for private repositories. Flag verification requires this approval even when the host already uses the token for pull request reviews.
- Reviews requires a verifier at composition. A local-only host explicitly registers the local-only verifier. Flag registration gives verification one five-second budget before acquiring the writer lock. On expiry, it saves the local branch and SHA. Caller cancellation stops registration, and a confirmed repository mismatch rejects it.
- Resolve the checkout's actual origin through its retained connection. An unsupported stored endpoint or origin yields an unavailable source. Compare the repository identity from provider metadata before checking the commit. A different identity yields a mismatch even if the same SHA exists there. A GitHub owner transfer can still verify when the native ID and connection match.
- Verify the exact SHA by native repository ID. HTTP 404 yields an absent commit match. A match requires HTTP 200 with the requested SHA. After a match or identity mismatch, Workspace samples the origin, checkout path and retained remote state again and discards the observation if any value changed. That check ends before the separate Flag write. Cancellation propagates to the caller.
- A successful read supplies the observed provider identity, canonical service endpoint and lowercase SHA. The optional GitHub commit HTML URL or Azure Repos remote URL must name that commit in the verified repository within the selected service path. Azure Repos can omit the project in its link. The retained link includes the project from the verified metadata to keep the repository unambiguous.
- Link a registered local checkout through `designer_checkout_bind` after registering its provider and hosted source. Designer checks current code access, then verifies that the checkout origin matches that source before storing the binding. Flag verification resolves only identity first, so a failed ref lookup cannot hide a mismatch. Raise a Flag in that checkout with the full reviewed SHA.
- Flag details use the URL retained at registration and open it through the host. The overview and detail keep the local branch and SHA when the optional hosted document cannot be read. The warning identifies the Flag and failure type so a damaged record can be traced. A Flag without a usable URL shows its existing repository label and plain-text SHA when recorded.

- Contract tests use controlled HTTP responses and synthetic credentials to pin request destinations, commit failure classifications and the original transport exception. The malformed URL case exercises decoding on a live JSON element. Disposal misuse stays outside the wire tests because the reader owns JSON lifetime. Live provider availability and credential issuance stay outside this suite. [Hosted commit contract tests](../tests/Epic.ContractTests/WorkspaceHostedCommitTests.cs)
- Unit tests exercise ambiguous bindings and unavailable inputs through owned ports, and pin the accepted SHA shapes, native identity and result invariants independently of provider support. [Checkout policy](../tests/Epic.UnitTests/WorkspaceHostedCommitVerifierTests.cs), [object IDs](../tests/Epic.UnitTests/GitObjectIdTests.cs), [native repository identity](../tests/Epic.Domain.Tests/RepositoryIdentityTests.cs), [verification results](../tests/Epic.UnitTests/HostedCommitVerificationTests.cs)
