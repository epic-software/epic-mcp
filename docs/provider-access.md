# Provider access

Local workspace and Git operations do not need a provider token. For hosted reviews or work-item access, configure only the provider you need. Set the token in the environment of the Epic host and restart your client. Keep credentials out of repository files, logs, and issue reports.

## Azure DevOps personal access token

Create an organization-scoped PAT under **User settings > Personal access tokens > New Token**. Grant **Work Items (Read)** for work item reports and **Code (Read)** for pull requests. Comment writes need **Code (Read & write)**. See [Microsoft's PAT setup](https://learn.microsoft.com/en-us/azure/devops/organizations/accounts/use-personal-access-tokens-to-authenticate?view=azure-devops).

```powershell
$env:EPIC_ADO_PAT = '<your-pat>'
```

In Bash or Zsh, use `export EPIC_ADO_PAT='<your-pat>'`.

To keep the PAT out of plain-text files, store it in your operating system's credential store and read it from a launcher script. See [Store provider tokens securely](secure-pat.md) for macOS, Linux and Windows.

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

Workspace owns provider access for the host. Pull requests, repositories, comments, issues and Azure DevOps work item reports use the host grant. Repository candidate listing, link resolution, Designer hosted reads and hosted Flag verification use the workspace grant. A workspace grant sends a token only to an endpoint you approve for that workspace. Set `EPIC_PROVIDER_CREDENTIAL_SCOPES` to a comma-separated list of `workspace-id=endpoint` entries.

```powershell
$env:EPIC_PROVIDER_CREDENTIAL_SCOPES = '<workspace-id>=https://github.com,<workspace-id>=https://dev.azure.com/<organization>'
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

### Credentials per connection in a custom host

A custom .NET host that keeps a credential per provider connection, instead of one token per provider, implements `IProviderCredentials` itself and registers it before it composes Workspace. Every provider request asks the policy anew and Epic keeps no credential, so the policy keeps what it issues and answers from any thread. It may wait for its provider before it answers.

| Member | Asked for | What the request names |
| --- | --- | --- |
| `ForConnectionAsync` | Each hosted read: candidate listing, link resolution, Designer hosted reads, hosted Flag verification and work item reads | The provider connection of the workspace, the access, and the native repository IDs the read is for. The IDs are empty when the read lists candidates or finds a repository by name. |
| `ForOriginAsync` | Each GitHub request of Reviews: pull requests, comments, issues and repository discovery | The provider, the access, and the repository as `https://github.com/owner/repository` in lower case. Repository discovery names the account as `https://github.com/owner`. |
| `Refused` | A 401, or a 403 that is not a rate limit, to a request that carried the issued token | The credential instance the policy issued. The request is not sent again. |
| `ForHost`, `ForConnection`, `IsConfigured` | The Azure DevOps connector, and the default answer of the two requests above | The provider, or the connection. |

`ForConnectionAsync`, `ForOriginAsync` and `Refused` have a default implementation. A policy that implements only the three synchronous members answers every request from them, as `ProviderCredentials` does: a hosted read gets the workspace grant of its connection and a Reviews call gets the host grant, whatever the access and the repository.

A policy that issues a credential per request implements `ForConnectionAsync` and `ForOriginAsync`. The synchronous members know neither the access nor the repository of a request and cannot wait, so they cannot carry the decision of such a policy. `ForHost` and `IsConfigured` answer for a token of the host alone: without one, a credential under the host grant without a token, and `false`. `ForConnection` issues nothing: it returns a credential under the host grant without a token and does not throw. Nothing is sent with such a credential. A hosted read that is handed it fails as unavailable, and a Reviews call fails as missing credentials. `ForConnection` does not return `ProviderCredential.Anonymous` there, because a read would then go out as a public read without the decision of the policy. No hosted read and no GitHub request of Reviews asks the synchronous members of such a policy. The Azure DevOps connector and its settings page ask only `ForHost` and `IsConfigured`, so they go by a token that the host configures for Azure DevOps.

The access says what the request does, so a policy can issue a credential that permits that and nothing more. A read never asks for the access of a write.

| Access | Requests |
| --- | --- |
| `Discover` | List repository candidates, resolve a repository identity by name or by native ID, list the repositories of an account, read who an issue target is |
| `Code` | Read branches, commits, trees and files of one repository |
| `Reviews` | Read pull requests with their commits, files, reviews, checks and branch rules |
| `Comment` | Post, answer, edit or delete a pull request comment |
| `Issue` | Open an issue |
| `WorkItems` | Read Azure DevOps work items |
| `Runs` | Read pipeline runs. No request of this repository asks for it yet. |

A policy creates a credential with one of three factories. The token goes in and no public member returns it, and its text form names the provider, the grant and a state only.

```csharp
public sealed class ConnectionCredentials(IConnectionTokens tokens) : IProviderCredentials
{
    public async ValueTask<ProviderCredential> ForConnectionAsync(ProviderCredentialRequest request, CancellationToken cancellationToken)
    {
        string? token = await tokens.IssueAsync(request.Connection.Id, request.Access, request.NativeRepositoryIds, cancellationToken);
        return token is null
            ? ProviderCredential.Anonymous(request.Connection.Provider)
            : ProviderCredential.Installation(request.Connection.Provider, token);
    }

    public async ValueTask<ProviderCredential> ForOriginAsync(ProviderOriginCredentialRequest request, CancellationToken cancellationToken)
    {
        string? token = await tokens.IssueAsync(request.Origin, request.Access, cancellationToken);
        return token is null
            ? throw WorkspaceProviderException.NotFound("This repository has no connection in the workspace.")
            : ProviderCredential.Installation(request.Provider, token);
    }

    public void Refused(ProviderCredential credential) => tokens.Drop(credential);

    public ProviderCredential ForHost(string provider) => ProviderCredential.PersonalToken(provider, ProviderGrant.Host, null);
    public ProviderCredential ForConnection(WorkspaceProviderConnection connection) => ProviderCredential.PersonalToken(connection.Provider, ProviderGrant.Host, null);
    public bool IsConfigured(string provider) => false;
}
```

- `ProviderCredential.PersonalToken` carries a token that a person or an operator configured, under the grant the policy names. `ProviderCredential.Installation` carries a short-lived token that the provider issued to the host for one installation of its application, under the workspace grant. It refuses an empty token, because a workspace credential without a token is a public read. `ProviderCredential.Anonymous` is that public read.
- A hosted read sends a credential only when it names the provider of the connection under the workspace grant. A Reviews call sends a credential only when it names GitHub and carries a token, under the grant the policy chose.
- GitHub lists repository candidates from `installation/repositories` with an installation credential and from `user/repos` with a personal token. A list never joins pages of both. The route of an installation announces its number of repositories, and a list that ends with fewer fails as incomplete instead of being shown as complete.
- A policy that cannot issue a credential throws `WorkspaceProviderException` with a message that is safe to show. A hosted read fails with that exception. A Reviews call fails as unavailable for `WorkspaceProviderException.Unavailable` and as missing credentials otherwise, with the same message. Nothing is sent in either case.
- The wait of `ForConnectionAsync` ends with the caller's cancellation and lies outside the 10 seconds of the hosted read. The wait of `ForOriginAsync` counts against the 100 seconds of its Reviews operation.
- Obtaining a token from a provider application, such as signing its request or finding its installation, is the work of the host. This repository holds none of it.

[Hosted read requests](../tests/Epic.ContractTests/HostedCredentialRequestTests.cs), [Reviews call requests](../tests/Epic.Connectors.Tests/GitHubOriginCredentialTests.cs)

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
- GitHub can report a secondary rate limit with a 403 that has no throttling header. Reviews calls and hosted reads then read at most 16 KiB of the answer and take a message that names a secondary rate limit as a throttle. The request fails as rate limited, is not sent again and is not reported to the policy as a refused credential. [Reviews checks](../tests/Epic.Connectors.Tests/GitHubOriginCredentialTests.cs), [hosted read checks](../tests/Epic.ContractTests/DesignerProviderTests.cs)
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
- [Credential requests of hosted reads](../tests/Epic.ContractTests/HostedCredentialRequestTests.cs)
- [Credential requests of GitHub Reviews calls](../tests/Epic.Connectors.Tests/GitHubOriginCredentialTests.cs)
