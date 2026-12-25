# Connect to hosted Epic MCP

Choose one connection per client. Both require an account the Epic host admits.

| I want to | Connection | Address | Client ID |
| --- | --- | --- | --- |
| Use hosted Index and workspace tools directly from Claude | [Remote MCP](#remote-mcp-in-claude) | `https://mcp.example.org/mcp` | Claude connector |
| Open the Epic app, use shared Backlog or work with both local and hosted indexes | [Epic on Windows](#epic-on-windows) | `https://mcp.example.org` | Local Epic |

Ask the host operator for access, the address and the public client ID for your route. Replace the example values below. The two registrations have different sign-in callbacks. Neither needs a client secret.

## Remote MCP in Claude

This route runs on the host. You can skip the Windows installation. The hosted tool list includes `platform_whoami`, `workspace_catalog` and Index tools. For `epic_open` or Backlog, use [Epic on Windows](#epic-on-windows).

1. Open **Settings > Connectors**. If your organization already provides Epic, select **Connect** and skip to step 4. On Team or Enterprise, an owner adds the connector under **Organization settings > Connectors** first.
2. Select **Add custom connector**, enter `https://mcp.example.org/mcp` and name the connector `Epic Hosted`. Keep the `/mcp` path.
3. Choose **OAuth**, then **Your own OAuth client**. Enter the Claude connector client ID (`<claude-client-id>`), leave the client secret empty and save.
4. Connect with your admitted work account. In a new conversation, enable **Epic Hosted** and ask “Use Epic Hosted to call `platform_whoami`, then list the indexes with `index_catalog`. Make no changes.”

Check that the account and workspace are the ones you expect. An empty catalog can be a successful result. Opening the endpoint in a browser without signing in normally returns HTTP 401.

## Epic on Windows

Your MCP client starts `Epic.Mcp.Host.exe` over standard input and output (stdio). Epic connects to the host over HTTPS. The local database holds your workspaces and local copies. Signing in does not upload them.

Use a Windows x64 build with connected mode and Backlog. Keep the same PowerShell window open for the following steps. For an existing installation, keep its database and [follow the upgrade procedure](../ONBOARDING.md#update-or-recover-an-installation) before pointing an existing registration at a new build.

### 1. Get the program

**From a package.** Save the approved `epic-win-x64.zip` and `epic-win-x64.zip.sha256` together. Open PowerShell in that folder. [Check the package source](../ONBOARDING.md#get-an-approved-package) before extracting.

```powershell
$ErrorActionPreference = 'Stop'
$zip = Join-Path $PWD 'epic-win-x64.zip'
$expected = ((Get-Content -LiteralPath "$zip.sha256" -Raw).Trim() -split '\s+')[0]
if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $expected) { throw 'Checksum mismatch.' }
$epicHome = Join-Path $env:LOCALAPPDATA 'EpicConnected\app'
if (Test-Path -LiteralPath $epicHome) { throw 'Choose an unused program folder.' }
Expand-Archive -LiteralPath $zip -DestinationPath $epicHome
```

**From this branch.** Skip the package step. With the [source prerequisites](../ONBOARDING.md#build-from-source) installed, use PowerShell 7. If you need a checkout, run the following commands in a folder where you keep source code.

```powershell
git clone --branch feat/connected-mode --single-branch https://github.com/epic-software/epic-mcp.git
Set-Location epic-mcp
```

From the root of the checkout, publish to an empty folder. If you already built this revision, reuse its folder.

```powershell
./epic.ps1 doctor
$build = 'artifacts/connected-' + (git rev-parse --short=8 HEAD)
./epic.ps1 publish -Runtime win-x64 -SelfContained -Output $build
$epicHome = Join-Path $PWD $build
```

### 2. Prepare a new local database

Run this once for a new installation. Keep a separate path if you already use standalone Epic.

```powershell
$ErrorActionPreference = 'Stop'
$exe = Join-Path $epicHome 'Epic.Mcp.Host.exe'
if (!(Test-Path -LiteralPath $exe)) { throw 'Check the Epic program folder.' }
$database = Join-Path $env:LOCALAPPDATA 'EpicConnected\epic.db'
if (Test-Path -LiteralPath $database) { throw 'Choose a new database path for a first install.' }
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $database) | Out-Null
& (Join-Path $epicHome 'Epic.Database.Migrations.exe') prepare $database
if ($LASTEXITCODE -ne 0) { throw 'Database preparation failed.' }
```

### 3. Sign in

Use the host origin without `/mcp` and the client ID for **local Epic**. Run the command in your terminal as the Windows user who runs the MCP client.

```powershell
$origin = 'https://mcp.example.org'
$clientId = '<local-epic-client-id>'
$modules = 'reviews,index,workspace-catalog,backlog'
& $exe sign-in --host $origin --client-id $clientId
if ($LASTEXITCODE -ne 0) { throw 'Complete sign-in before registering Epic.' }
```

Finish sign-in in the browser and wait for **Signed in** in the terminal. Epic keeps the sign-in under this Windows account. Leave passwords, access tokens and view tickets out of client configuration.

### 4. Register one local server

Use the block for your client. If `epic-connected` exists, review that entry before changing it. Preserve any extra [modules](client-setup.md#module-selection) and local access limits. The four settings below must reach the process the client starts. Setting them in a separate terminal does not configure a desktop app.

**Codex CLI**

```powershell
codex mcp add epic-connected --env "EPIC_DATABASE=$database" --env "MCP_MODULES=$modules" --env "EPIC_HOSTED_URL=$origin" --env "EPIC_HOSTED_CLIENT_ID=$clientId" -- $exe
if ($LASTEXITCODE -ne 0) { throw 'Codex registration failed.' }
```

**Claude Code**

```powershell
claude mcp add --scope user --transport stdio epic-connected --env "EPIC_DATABASE=$database" --env "MCP_MODULES=$modules" --env "EPIC_HOSTED_URL=$origin" --env "EPIC_HOSTED_CLIENT_ID=$clientId" -- $exe
if ($LASTEXITCODE -ne 0) { throw 'Claude Code registration failed.' }
```

**Claude Desktop**

Generate a JSON entry with the absolute paths and settings from the earlier steps.

```powershell
[ordered]@{
    mcpServers = @{
        'epic-connected' = @{
            command = $exe
            args = @()
            env = @{
                EPIC_DATABASE = $database
                MCP_MODULES = $modules
                EPIC_HOSTED_URL = $origin
                EPIC_HOSTED_CLIENT_ID = $clientId
            }
        }
    }
} | ConvertTo-Json -Depth 5
```

Open **Settings > Developer > Edit Config**. For a new file, paste the generated JSON. If the file already has `mcpServers`, merge only the `epic-connected` entry into it. Keep the other entries.

To let the Designer tool send the text of source lines to this host, add `EPIC_HOSTED_SOURCE_TEXT` with the same value as `EPIC_HOSTED_URL`. Leave it out otherwise: without it, evidence goes to the host with paths and line ranges only. [Connected mode settings](security-configuration.md#connected-mode) explains the choice.

### 5. Verify the connection

Quit and restart the client. In a new chat, ask it to use **epic-connected** for these read-only checks.

- “Call `index_catalog` and `backlog_catalog` with `storage` set to `connected`. Show the storage and workspaces. Make no changes.”
- “Open Epic in Backlog.” Check the host and workspace before editing a shared plan. Clients that support MCP Apps can display the interface.

Both catalogs should report `connected`. Use `storage` set to `local` for the PC copy. Connected writes are shared. When a write accepts `storage`, choose its destination explicitly. Signing in does not give a planner authority to approve a gate.

### Troubleshooting

| Symptom | Check |
| --- | --- |
| Startup refuses the host address | Supply the HTTPS origin alone for local Epic. Check that the local client ID is present. |
| Startup reports `MCP_ALLOWED_WORKSPACES` | A local allowlist cannot limit hosted workspaces. Even an empty value counts as set. Use a separate connected configuration with host-managed access, or keep the restricted installation standalone. |
| Only local data or no Backlog tools appear | Check the selected server, its four environment entries and the build it launches. The standard installer registration omits Backlog and the two host settings. |
| Sign-in repeats or access is denied | Confirm the client ID belongs to this route, sign in with the admitted account and check the host operator has granted access. A reviewer role change may require a new sign-in. |
| Index shows an old snapshot or says its view expired | Reopen Index with `epic_open`. When the page cannot call tools, the host can supply a read-only Index view. The host must allow the page's origin. |
| The host is unavailable | Check connectivity and retry a read. After an interrupted write, check the original operation before submitting anything again. |

### Disconnect

For the remote connector, disconnect **Epic Hosted** in Claude. For Windows, close the clients and run the following command using the same program, origin and local client ID. This removes the saved sign-in for all local registrations using that pair under your Windows account. It leaves the databases intact.

```powershell
& $exe sign-out --host $origin --client-id $clientId
```

To return to standalone mode, omit both `EPIC_HOSTED_URL` and `EPIC_HOSTED_CLIENT_ID` from the local registration and restart the client.

## Sources

- [Epic connected-mode settings](security-configuration.md#connected-mode)
- [Epic client setup](client-setup.md) and [Backlog](backlog.md)
- [Claude custom connectors](https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp)
- [Codex MCP setup](https://developers.openai.com/codex/mcp/)
- [Claude Code MCP setup](https://code.claude.com/docs/en/mcp)
- [Local MCP servers in Claude Desktop](https://modelcontextprotocol.io/docs/develop/connect-local-servers)
