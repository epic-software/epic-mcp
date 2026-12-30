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

Workspace reads use public access when approval or a token is absent. That public access exists for GitHub only: Azure DevOps answers a read by repository ID without a credential with its sign-in, also for a public project, so an Azure DevOps repository is read with a credential and looks like content that does not exist without one. A private repository then looks the same as one that does not exist, and a Flag can retain its SHA and branch without a hosted identity. A configured token containing a control or non-ASCII character fails validation under either grant. A 401 or 403 that refuses an approved token is reported as unavailable evidence. `WorkspaceProviderException.Reason` tells the two apart: `CredentialRefused` for the 401, when the provider does not accept the token, and `PermissionDenied` for the 403, when it knows the token and refuses this read. Azure DevOps can answer a bad or ended token with its sign-in instead of a 401: a redirect, or a 203 with a page. A hosted read counts either as a refused token and neither follows the redirect nor reads the page. Without a token the same answer looks like content that does not exist. A redirect of GitHub can mean a renamed repository and refuses no token. [Sign-in checks](../tests/Epic.ContractTests/HostedSignInAnswerTests.cs), [Credential scope checks](../tests/Epic.ContractTests/DesignerProviderTests.cs)

Repositories > Overview lists repositories from the workspace's registered connections and excludes tracked repositories. Each connection reports its own failure. GitHub listing requires a workspace-approved credential to enumerate repositories visible to its account. A public GitHub repository can still be resolved directly by HTTPS URL. Azure DevOps lists from the registered organization endpoint. Provider credentials read metadata. Git uses the operator's Git sign-in for the actual clone and pull request fetch.

A host that shows candidates page by page calls `IWorkspaceHostedRepositoryDiscovery.ListPageAsync`. Pass null for the first page and then the `NextCursor` of the page before, until it is null. A page holds at most 100 repositories, can be empty and still have a next one, and costs one request to the provider. One page cannot see another, so a walk whose pages repeat a repository across pages can end without a failure while it holds fewer repositories than exist. A caller that needs the whole list or a failure uses `ListAsync`.

- GitHub answers its own page. Azure DevOps answers every repository of the organization at once, up to 16 MiB, and the reader cuts a page from it in the order of the repository IDs, without the disabled ones. `ListAsync` reads the whole list, up to 100 GitHub pages or the same 16 MiB from Azure DevOps, in the order of the provider. Both keep a repository that Azure DevOps answers twice once.
- The list can change between two pages. A repository can then appear twice or be missed. On Azure DevOps a repository that is deleted in between moves no other.
- A cursor has no meaning to a caller and holds no credential and no address. Text that is not exactly a cursor of the provider is an invalid request, refused before a credential is asked for. A cursor names a position and not a connection, so use it only with the connection that returned it.
- A cursor holds no state and does not expire, so after a failed page the same cursor can be sent again. When the page failed because the kind of the credential changed, only a new walk from null works.
- A list that cannot be continued or completed fails as unavailable: the kind of the GitHub credential changed since the page before, a later page is hidden, the list of an installation ends below its announced number, a full page of an installation passes that number, a page of an installation repeats a repository of its own, or a hundredth page is not the end. An Azure DevOps organization that does not exist or that the connection cannot see is not found.

[Paged listing checks](../tests/Epic.ContractTests/HostedRepositoryPageTests.cs)

Database preparation scopes each retained endpoint to the workspaces with a hosted checkout, Designer source, or work-item reference using it. Endpoints without a recorded use retain their IDs. Register the same endpoint again in each workspace that needs it. [Workspace migration coverage](../tests/Epic.ContractTests/WorkspaceStorageContractTests.cs)

A .NET host that only wants to know which repository an address names calls `HostedRepositoryAddressParser.TryParse` in `Epic.Workspace.Contracts`. It needs no composed reader, reads the text alone and contacts no provider. For the HTTPS address of a repository on `github.com`, `dev.azure.com` or `{organization}.visualstudio.com` it gives the provider, the canonical service address and the locator, as `IWorkspaceHostedRepositoryDiscovery.ParseAddress` does. For any other address it answers `false` where `ParseAddress` throws. An accepted address can still name a repository that does not exist. [Address checks](../tests/Epic.UnitTests/HostedRepositoryAddressParserTests.cs)

Both refuse these addresses:

- An SSH address, and an HTTPS address with credentials, another port, a query or a fragment. The clone address that Azure DevOps itself shows, `https://{organization}@dev.azure.com/{organization}/{project}/_git/{repository}`, is refused because of its user name. Remove the part up to and including the `@`.
- `https://{organization}.visualstudio.com/DefaultCollection/{project}/_git/{repository}`. Leave out `DefaultCollection`.
- The short Azure DevOps form without a project, `https://dev.azure.com/{organization}/_git/{repository}`. Write the project, also when the repository has the same name.
- An address with a `.` or `..` segment, a backslash, a control character, or white space before or after it. Linking a repository by its address drops the white space around the typed text first.
- An address whose host is not written the way it is read, such as one with an invisible mark in it.
- An address with a doubled slash in its path. Only at the end of a GitHub address are more slashes accepted.
- A name that the provider cannot hold: a GitHub repository that still ends in `.git` after one such suffix is taken off, and an Azure DevOps project that begins with an underscore. A find by locator, `ResolveAsync`, refuses such a project as well, as an invalid request, before a credential is asked for. [Locator checks](../tests/Epic.ContractTests/HostedAzureDevOpsLocatorTests.cs)

The connector factories now take a provider transport and an `IProviderCredentials` policy. A custom .NET host that previously passed a token delegate can register the Workspace policy with its own lookup. The policy still checks each workspace approval and issues credentials for the correct grant.

```csharp
services.AddSingleton<IProviderCredentials>(_ =>
    new ProviderCredentials(approvedWorkspaceEndpoints, variable => credentialStore.Read(variable)));
```

`ProviderCredentials` lives in `Epic.Workspace.Data.Providers`. The lookup receives `EPIC_GITHUB_TOKEN` or `EPIC_ADO_PAT` by setting name. Compose Workspace to register the transports and connector services. A host that only reads hosted repositories can [compose the readers alone](#hosted-repository-readers-in-a-custom-host).

### Credentials per connection in a custom host

A custom .NET host that keeps a credential per provider connection, instead of one token per provider, implements `IProviderCredentials` itself and registers it before it composes Workspace. Every provider request asks the policy anew and Epic keeps no credential, so the policy keeps what it issues and answers from any thread. It may wait for its provider before it answers.

| Member | Asked for | What the request names |
| --- | --- | --- |
| `ForConnectionAsync` | Each hosted read: candidate listing, link resolution, branch lists, tree reads, runs reads, Designer hosted reads, hosted Flag verification and work item reads | The provider connection of the workspace, the access, and the native repository IDs the read is for. The IDs are empty when the read lists candidates or finds a repository by name. |
| `ForOriginAsync` | Each GitHub request of Reviews: pull requests, comments, issues and repository discovery | The provider, the access, and the repository as `https://github.com/owner/repository` in lower case. Repository discovery names the account as `https://github.com/owner`. |
| `Refused` | A 401, or a 403 that is not a rate limit, to a request that carried the issued token. For a hosted read of Azure DevOps also a 203 or a redirect, which is its sign-in | The credential instance the policy issued. The request is not sent again. |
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
| `Runs` | Read the GitHub Actions runs of one repository, and one run with its jobs. On GitHub this needs the repository permission **Actions** with read access |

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
- A policy that cannot issue a credential throws `WorkspaceProviderException` with a message that is safe to show. A hosted read fails with that exception. A Reviews call to a policy that states no reason fails as unavailable when the `Failure` of that exception is `Unavailable` and as missing credentials otherwise, with the same message. Nothing is sent in either case.
- A policy that knows why it can issue none states it with the factory of that reason: `RateLimited` and `Outage`, each with the wait when the provider stated one, `CredentialRefused` or `PermissionDenied`. The caller of a hosted read then finds the same `Reason` and `RetryAfter` as for an answer to the read itself. `Unavailable` states no reason. A Reviews call fails with the same message and with the kind that fits the reason: `Authentication` for `CredentialRefused`, `Permission` for `PermissionDenied` and `RateLimit` for `RateLimited`. Any other reason keeps the kind of the rule above. The failure of a Reviews call has no field for the wait, so a policy that wants a person to see it names it in the message.
- The wait of `ForConnectionAsync` ends with the caller's cancellation and lies outside the 10 seconds of the hosted read. The wait of `ForOriginAsync` counts against the 100 seconds of its Reviews operation.
- Obtaining a token from a provider application, such as signing its request or finding its installation, is the work of the host. This repository holds none of it.

[Hosted read requests](../tests/Epic.ContractTests/HostedCredentialRequestTests.cs), [Reviews call requests](../tests/Epic.Connectors.Tests/GitHubOriginCredentialTests.cs)

### Hosted repository readers in a custom host

A custom .NET host that only reads hosted repositories composes the readers alone, without the Workspace module and without the Azure DevOps SDK. It references `Epic.Workspace.Data.Providers`, which reaches `Epic.Connectors.GitHub` and `Epic.Connectors.Ado.Rest` and no package of the SDK. `AddHostedRepositoryReaders` registers the reader behind `IWorkspaceHostedRepositories`, `IWorkspaceHostedRepositoryLookup`, `IWorkspaceHostedRepositoryDiscovery`, `IWorkspaceHostedCommitReader` and `IWorkspaceHostedRepositoryResolver`. The host registers what the reader needs:

| Registration | For |
| --- | --- |
| `TimeProvider` | The deadline of every read |
| `IProviderCredentials` | The credential of every read |
| `GitHubTransport` | Reads of GitHub |
| `AdoRestTransport` | Reads of Azure DevOps |

```csharp
services.AddSingleton(TimeProvider.System);
services.AddSingleton<IProviderCredentials, ConnectionCredentials>();
services.AddKeyedSingleton(ProviderEndpoint.GitHub, (provider, _) => new ProviderPipeline(
    ProviderEndpoint.GitHub, GitHubTransport.CreatePrimaryHandler(), provider.GetRequiredService<TimeProvider>()));
services.AddKeyedSingleton(ProviderEndpoint.AzureDevOps, (provider, _) => new ProviderPipeline(
    ProviderEndpoint.AzureDevOps, AdoRestTransport.CreatePrimaryHandler(), provider.GetRequiredService<TimeProvider>()));
services.AddSingleton(provider => new GitHubTransport(
    provider.GetRequiredKeyedService<ProviderPipeline>(ProviderEndpoint.GitHub), provider.GetRequiredService<TimeProvider>()));
services.AddSingleton(provider => new AdoRestTransport(
    provider.GetRequiredKeyedService<ProviderPipeline>(ProviderEndpoint.AzureDevOps), provider.GetRequiredService<TimeProvider>()));
services.AddHostedRepositoryReaders();
```

- A transport sends through its pipeline and does not dispose it. The container that built the pipeline disposes it, and with it the primary handler.
- A transport is resolved at the first read of its provider. A host that reads one provider can leave the transport of the other out: a read of that other provider then fails with the `InvalidOperationException` of the container, which names the missing transport, and nothing is sent. The work item provider of `AddWorkspaceProviders` needs the Azure DevOps transport, `IProviderCredentials` and `TimeProvider` when it is resolved, before its first read.
- `AddWorkspaceProviders` calls `AddHostedRepositoryReaders` and adds the work item provider, which reads through the same `AdoRestTransport` and needs no SDK either. The Workspace module registers one Azure DevOps pipeline, one `AdoRestTransport` on it and one `AdoTransport` built on that transport, so the hosted reads and the SDK send through the same pipeline.
- Activities of Azure DevOps requests carry the source name `AdoRestTransport.ActivitySourceName`, which equals `AdoConnector.ActivitySourceName`.

[Composition checks](../tests/Epic.ContractTests/HostedReaderCompositionTests.cs), [plain transport checks](../tests/Epic.Connectors.Tests/AdoRestTransportTests.cs), [SDK reach checks](../tests/Epic.Architecture.Tests/LayeringTests.cs)

## Branches and tree of a hosted repository

`IWorkspaceHostedRepositories` reads the branches and the tree of a resolved repository, beside its head and its files. Both reads ask the policy for code access to that one repository, send through the pipeline of the provider and follow no redirect.

| Read | GitHub | Azure DevOps |
| --- | --- | --- |
| `ListBranchesAsync` | `branches`, 100 a page, at most 100 pages | `refs` below `heads/`, 1,000 a page, at most 8 pages |
| `ReadTreeAsync` | The commit, one Git tree for each folder of the path, then the tree of the folder, with `recursive=1` for every level | One `items` read with the folder as scope path and the recursion level `full` or `oneLevel`, pinned to the commit |

- A branch carries its full name, such as `refs/heads/main`, and the commit it points at. A list that does not end within its pages fails as unavailable and is never returned as complete. A list with a name that Git cannot hold as a branch fails as invalid metadata.
- `ResolvedHostedRepository.DefaultBranch` names the default branch in the same form. It is null when the provider states none, or one that Git cannot hold as a branch. It is the setting of the provider and need not name a branch that exists.
- `ResolvedHostedRepository.OwnerId`, `Visibility` and `IsDisabled` say who owns a found repository, who can see it and whether it is disabled. A listing, a find by locator and a find by ID all carry the owner and the visibility. A find never returns a disabled repository. A listing and the read of a checkout's origin state that one is disabled. The owner is the ID of the account on GitHub and the ID of the project on Azure DevOps, which states no other owner. It is null when the provider states none that is valid. `Visibility` is `Public` when the provider states that anyone can read the repository, `Private` for anything else it states, such as `internal` on GitHub, and null when it states nothing usable. On Azure DevOps it is the visibility of the project. Treat null as not known to be public. A disabled flag that is not a boolean fails the read as invalid metadata.
- The candidate listing leaves disabled Azure DevOps repositories out. GitHub lists a disabled repository with `IsDisabled` true. A find of a disabled repository of either provider fails as unavailable with the reason `RepositoryDisabled`, so a repository that a find returns is always one whose code could be read. Nothing but the find is sent then, and the policy is told of no refused credential. A read of the branches, the head, the tree, the files or the runs of a repository that a listing returned with `IsDisabled` true fails with the same reason before a credential is asked for. `ResolveOriginAsync` returns the identity of a disabled repository with `HostedRemoteIdentity.IsDisabled` true, so a caller compares the identity first and then reads no code of it. Adopting a checkout accepts the identity of a disabled repository, because it reads no code. [Repository fact checks](../tests/Epic.ContractTests/HostedRepositoryFactsTests.cs), [origin checks](../tests/Epic.ContractTests/HostedDisabledOriginTests.cs)
- A tree read takes the full ID of a commit, a folder path with forward slashes that is empty for the root, and whether to read every level or one. Paths in the answer count from the root of the repository. An entry is a file, a folder, a symbolic link or a submodule and carries its object ID. GitHub states the size of a file and of a symbolic link. Azure DevOps states none, so `Size` is null there.
- The caller states the largest answer it accepts for the entries, from 1 byte to 64 MiB. That replaces the 4 MiB of other metadata, and a larger answer fails as unavailable however often it is read. On the way down to a folder, GitHub answers up to the larger of the two are read.
- The 10 seconds of a hosted read apply to each request. A branch list takes one request for each page. A GitHub tree read takes one for the commit, one for each folder of the path and one for the entries. The caller bounds the whole read with its cancellation token.
- GitHub cuts a large tree short. The read then returns the entries it got with `IsComplete` false, and a caller that read every level reads the folders it needs one by one. The part is the start of the tree in the order of the paths, so whole folders of the root can be missing from it: read the root one level to learn its folders. An Azure DevOps tree is returned as complete.
- A commit that is not a full object ID, a path with an empty, `.` or `..` segment, a backslash or a control character, a path of more than 4,096 characters and a size limit outside its range are refused before a credential is asked for. A path that names a file is an invalid request. So is a path that names nothing on GitHub. Azure DevOps answers a folder that does not exist with a 404, which is reported as not found, like a commit or a repository the connection cannot see. Azure DevOps finds a folder whatever the case of its path. Git counts paths that differ in case as different paths, so a path that differs in case from the folder the commit holds is an invalid request there as well.
- A GitHub answer that names another commit or another tree than the one asked for fails as unavailable. An Azure DevOps answer without the folder itself, in any case, fails as invalid metadata. So does an answer of either provider with an entry outside the folder, deeper than was asked for, with an empty, `.` or `..` segment, or twice. Another name is passed on as the provider gave it and can hold any character Git allows in a file name. A folder whose name holds a backslash or a control character is not read on its own; its entries come with a read of every level of a folder above it.
- `ReadHeadAsync` takes a fully qualified branch, such as `refs/heads/main`. A tag, a short name and any other reference that Git cannot hold as a branch, such as one with a `..` segment, is refused as an invalid request before a credential is asked for and before anything is sent. So is a reference of more than 1,024 characters, also when the branch list returned it. [Reference checks](../tests/Epic.ContractTests/HostedHeadReferenceTests.cs)
- `ReadFilesAsync` takes the full ID of a commit, in either case. Any other text, such as a branch or an abbreviated ID, is refused as an invalid request before a credential is asked for and before anything is sent. So is a file whose path or size limit a tree read would refuse, and one with an empty path, which names the root folder. [Commit checks](../tests/Epic.ContractTests/HostedFilesCommitTests.cs), [file request checks](../tests/Epic.ContractTests/HostedFileRequestTests.cs)

[Branch and tree checks](../tests/Epic.ContractTests/HostedCodeReadTests.cs)

## Runs of a hosted repository

`IWorkspaceHostedRepositories` reads the automated runs of a resolved repository. Both reads ask the policy for the access `Runs` to that one repository, by its stable ID, and send through the pipeline of the provider.

| Read | GitHub | Azure DevOps |
| --- | --- | --- |
| `ListRunsAsync` | `actions/runs`, one page of 100 | Not supported |
| `ReadRunAsync` | `actions/runs/{run_id}`, then `actions/runs/{run_id}/attempts/{attempt}/jobs`, 100 a page, at most 100 pages | Not supported |

- A read through an Azure DevOps connection is an invalid request. No credential is asked for and nothing is sent. The same holds for a page outside 1 to 100 and for a run ID that is not positive. After the page or the run ID, a repository with `IsDisabled` true is refused before the connection is looked at, so there the reason is `RepositoryDisabled` through Azure DevOps too.
- A repository ID in another form than a find returns it fails as unavailable, because a caller passes an ID it retained. No credential is asked for and nothing is sent. On GitHub that is anything but the plain decimal text of a positive number, such as `042`. On Azure DevOps it is anything but a GUID in lowercase with hyphens. This holds for every hosted read by repository ID, not for the runs alone, except that a runs read through Azure DevOps is an invalid request whatever the ID. [Repository ID checks](../tests/Epic.ContractTests/HostedRepositoryIdTests.cs)
- GitHub gives a fine-grained token or an application the runs of a private repository with the repository permission **Actions**, read access. A 403 to a read with a token fails as unavailable with the reason `PermissionDenied`.
- Both reads ask GitHub to leave out the pull requests of a run, which they do not use. A page of runs can be up to 16 MiB. The run and each page of its jobs keep the 4 MiB of other metadata. A larger answer fails as unavailable with the reason `ResponseTooLarge`.
- A page holds the runs in the order of GitHub, newest first, and the number of runs GitHub announces. GitHub can cap that number, so it is no proof of how many runs exist. The reader stops at page 100, so the newest 10,000 runs can be read. A run that starts between two reads moves the others down, so a caller that joins pages tells runs apart by their ID.
- A run always carries its ID, its latest attempt and the full ID of its head commit in lowercase. Every other fact is null when GitHub states none, or one that is not usable: text in which no character shows, such as white space, a zero-width space or nonspacing marks alone, text that is too long, text with a control character, a bidirectional control character, a line or paragraph separator or a tag character, text with a variation selector that stands first or directly after another one, a number that is not positive, a branch that Git cannot hold, or a time in a form that is not admitted. A name, a path, a title and a branch hold at most 1,024 UTF-16 units. A status, a conclusion, an event and a login hold at most 100.
- A time is admitted as an ISO 8601 date and time such as `2026-12-29T10:00:00Z`: with an upper-case `T`, with or without seconds and a fraction of a second, and with `Z` or an offset written `±hh:mm` or `±hh`. Anything else is null, including a time without a zone, a date alone and the basic form without separators.
- Whoever opens a pull request, also from a fork, can write the title of a run and the names of a workflow, a job and a step. Zero-width joiners and other format characters pass inside visible text, because emoji and several scripts need them. Text with a tag character, U+E0000 to U+E007F, is left out: a person does not see it and a program that reads the text does. So is text with one of the code points that Unicode reserves as ignorable beside them, U+E0080 to U+E00FF and U+E01F0 to U+E0FFF. Text with an emoji flag built from tag characters, such as the flag of Scotland, is therefore left out too. A run of variation selectors can carry hidden text as well, so a selector, U+FE00 to U+FE0F, U+E0100 to U+E01EF, U+180B to U+180D or U+180F, passes only directly after a character that is not one itself, as in an emoji, a keycap or an ideographic variation. A host treats the text as data and encodes it where it shows it.
- `Branch` is the short name GitHub states, such as `main`, and not a full reference. It can name a tag, or a branch of a fork. `Status`, `Conclusion` and `Event` are the words of GitHub, which adds words over time, so a caller expects words it does not know.
- `ReadRunAsync` returns the jobs of the latest attempt as GitHub lists them, with their steps. When only a part of the run was run again, a job that was not run again keeps the outcome of the attempt it ran in. `HostedRunJob.Attempt` names that attempt, and is null when GitHub states none. The read takes one request for the run and one for each 100 jobs, and the 10 seconds of a hosted read apply to each. The caller bounds the whole read with its cancellation token. A list of jobs that does not reach the count GitHub announces fails as unavailable and is never returned as complete. So does a full page of 100 that passes the count, because it need not be the last one. A page of more than 100 runs or jobs fails as invalid metadata.
- A run that does not exist or that the connection cannot see is not found. An answer about another repository or run, or with a job of a later attempt, fails as unavailable. A run or a job without a fact that identifies it fails as invalid metadata. One such run fails the whole page, also when the other 99 are usable. A run without a stated attempt is such a run.

[Runs checks](../tests/Epic.ContractTests/HostedRunReadTests.cs)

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
- Azure DevOps has two transports. `AdoRestTransport`, in `Epic.Connectors.Ado.Rest`, sends the plain REST reads and needs no SDK. `AdoTransport`, in `Epic.Connectors.Ado`, is built on it and adds the SDK connections.
- The Azure DevOps SDK transport leases SDK connections by admitted organization URL and credential fingerprint. It reads the current PAT while admitting the lease. A PAT rotation retires every connection using the old PAT across all organizations. An in-flight operation keeps its connection until it finishes.
- Each deadline covers body consumption, including Azure DevOps SDK buffering. A replay-safe read can retry an interrupted or stalled body within the same operation budget. Malformed JSON is an invalid response. Each GitHub Reviews operation shares one budget across pages and related requests.
- GitHub uses the status and headers of a throttled or transient read response even if its body is unreadable. A 503 with an advertised wait includes that delay in the failure message. [GitHub retry checks](../tests/Epic.Connectors.Tests/GitHubPullRequestTests.cs)
- A hosted read that the provider did not serve fails with `WorkspaceProviderException` and the failure `Unavailable`. Its `Reason` says why, and its `RetryAfter` holds the wait the provider stated, measured when the answer arrived. `RetryAfter` is null when no wait was stated, and never negative. It has no upper bound, so a caller that waits on it bounds it first. For a limit that GitHub shows in its status or in a `Retry-After` header that cannot be read it is one minute, the minimum that GitHub documents, which the answer itself did not state. A host decides by these two and not by the message. [Failed read checks](../tests/Epic.ContractTests/HostedReadFailureTests.cs)

| Reason | When | `RetryAfter` |
| --- | --- | --- |
| `RateLimited` | A 429, a 403 with `Retry-After`, or on GitHub a 403 with an exhausted quota or with a message that names a secondary rate limit | From `Retry-After` or the quota reset. One minute when GitHub shows the limit in its status or headers and states neither in a form that can be read. A `Retry-After` that cannot be read still shows the limit on both providers, and on Azure DevOps it states no wait. Null for a limit that only the message names, and for an Azure DevOps 403 or 429 without a `Retry-After` that can be read |
| `CredentialRefused` | A 401, or on Azure DevOps a 203 or a redirect, to a request with a token | Null |
| `PermissionDenied` | Any other 403 to a request with a token | Null |
| `Outage` | No answer within the budget, a network fault, a body that cannot be decoded, HTTP 408, or any status from 500 to 599. Only the transient ones of the table above are sent again | From `Retry-After`, or null |
| `ResponseTooLarge` | An answer larger than the read accepts. Trying again does not help | Null |
| `RepositoryDisabled` | A find of a repository that the provider states is disabled, a read of one that a listing returned, or a checkout binding to one. It serves no code, so none is asked for. The credential is not at fault, so retire nothing on it. Trying again does not help until the repository is enabled again | Null |
| `Unspecified` | Any other status, such as 400 or a redirect of GitHub, an answer about another object, a list that did not complete, or a credential that may not be sent for the connection. The read failed for a reason this reader cannot name. That is no refusal of the credential, so retire nothing on it, and nothing says that trying again will pass. Also every failure that is not `Unavailable` | Null |

- GitHub can report a secondary rate limit with a 403 that has no throttling header. Reviews calls and hosted reads then read at most 16 KiB of the answer and take a message that names a secondary rate limit as a throttle. The request fails as rate limited, is not sent again and is not reported to the policy as a refused credential. [Reviews checks](../tests/Epic.Connectors.Tests/GitHubOriginCredentialTests.cs), [hosted read checks](../tests/Epic.ContractTests/DesignerProviderTests.cs)
- Workspace owns and disposes both HTTP pipelines. Both Azure DevOps transports send through the one Azure DevOps pipeline and neither disposes it. Provider requests use explicit grants and a keyed primary handler factory (`ProviderEndpoint`). Host-wide HTTP client defaults apply only to other clients. This keeps credentials and replay policy at the provider boundary.

## Hosted commit verification

- Workspace verifies a full Git object ID for an authorized checkout with an unambiguous hosted binding. A checkout outside the host's scope or without a resolved binding yields an unavailable source before any Git or provider read. A malformed commit ID is rejected before either read.
- Configure [provider credential scopes](#provider-credential-scopes) for private repositories. Flag verification requires this approval even when the host already uses the token for pull request reviews.
- Reviews requires a verifier at composition. A local-only host explicitly registers the local-only verifier. Flag registration gives verification one five-second budget before acquiring the writer lock. On expiry, it saves the local branch and SHA. Caller cancellation stops registration, and a confirmed repository mismatch rejects it.
- Resolve the checkout's actual origin through its retained connection. An unsupported stored endpoint or origin yields an unavailable source. Compare the repository identity from provider metadata before checking the commit. A different identity yields a mismatch even if the same SHA exists there. A GitHub owner transfer can still verify when the native ID and connection match. The same repository that the provider states is disabled yields an unavailable source without a commit read.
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
- [Plain Azure DevOps REST transport](../tests/Epic.Connectors.Tests/AdoRestTransportTests.cs)
- [Hosted repository readers composed alone](../tests/Epic.ContractTests/HostedReaderCompositionTests.cs)
- [Credential grants](../tests/Epic.UnitTests/ProviderCredentialsTests.cs)
- [GitHub transport grant and origin checks](../tests/Epic.Connectors.Tests/GitHubConnectorTests.cs)
- [Credential requests of hosted reads](../tests/Epic.ContractTests/HostedCredentialRequestTests.cs)
- [Branch list and tree read of a hosted repository](../tests/Epic.ContractTests/HostedCodeReadTests.cs)
- [Runs of a hosted repository](../tests/Epic.ContractTests/HostedRunReadTests.cs)
- [Credential requests of GitHub Reviews calls](../tests/Epic.Connectors.Tests/GitHubOriginCredentialTests.cs)
