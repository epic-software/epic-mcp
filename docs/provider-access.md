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

Workspace owns the provider connections and reads hosted repositories and Azure Boards work items through them, by a locator the caller supplies and not by a local checkout. Designer is the module that uses those reads today. A token is therefore sent only to a provider endpoint you approve for a workspace. Set `EPIC_PROVIDER_CREDENTIAL_SCOPES` to a comma-separated list of `workspace-id=endpoint` entries:

```powershell
$env:EPIC_PROVIDER_CREDENTIAL_SCOPES = '<workspace-id>=https://github.com,<workspace-id>=https://dev.azure.com/<organization>'
```

The endpoint is `https://github.com` or an Azure DevOps Services organization. The workspace ID is the one `designer_workspace_list` returns. An approved GitHub endpoint gets `EPIC_GITHUB_TOKEN` and an approved Azure DevOps endpoint gets `EPIC_ADO_PAT`, so an approval covers every repository that token can read. The host does not start with an entry in another form, whichever modules are selected. The host log then names the variable and the position of the entry, never its value.

Without an approval the reads are anonymous, so Designer sees public repositories only. A private repository then looks the same as one that does not exist. A provider that refuses an approved token, with 401 or 403, is reported as unavailable evidence. Every failed provider read is written to the host log with the provider host, the route and the status. See [credential scope checks](../tests/Epic.ContractTests/DesignerProviderTests.cs).
