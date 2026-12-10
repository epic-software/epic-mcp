# Store provider tokens securely

Epic reads provider tokens from the environment of the host process. Do not put a token in a shell profile, a client configuration file, a repository file or a command line. Those places keep the value in plain text or in shell history.

Use this pattern on every platform:

1. Store the token in your operating system's credential store. Let the tool prompt for the value.
2. Write a small launcher script. It reads the token from the store, sets it for that process only, and starts the Epic host.
3. Point your MCP client at the launcher. Do not add the token to the client's `env` settings.

The examples use `EPIC_ADO_PAT` for an Azure DevOps personal access token (PAT). For a GitHub token, use `EPIC_GITHUB_TOKEN` and a separate item name, such as `epic-github-token`. See [provider access](provider-access.md) for the scopes each token needs.

## Rules for all platforms

- The launcher holds no secret. Do not commit it to a repository.
- Create the PAT with the shortest expiry and the fewest scopes that you need.
- To rotate a PAT, replace the stored value. The launcher needs no change. Restart your client afterward.
- If you suspect exposure, revoke the PAT under **User settings > Personal access tokens** in Azure DevOps.
- Confirm that the launcher fails when the item is missing. A launcher that starts the host with an empty token gives unclear errors.

## Windows

Windows has no built-in command that both stores a secret and reads it back for a script. Use the `Microsoft.PowerShell.SecretManagement` module with the `Microsoft.PowerShell.SecretStore` vault. It works in PowerShell 7 and later. The vault encrypts secrets for your user account.

1. Install the modules and register a vault. Run this once.

   ```powershell
   Install-Module Microsoft.PowerShell.SecretManagement, Microsoft.PowerShell.SecretStore -Scope CurrentUser
   Register-SecretVault -Name EpicVault -ModuleName Microsoft.PowerShell.SecretStore
   ```

   By default the vault asks for a password. A launcher started by an MCP client cannot answer that prompt. To avoid the prompt, run `Set-SecretStoreConfiguration -Authentication None -Interaction None`. The vault is then protected by your Windows account only, so any process running as you can read it.

2. Add the PAT. The command prompts for the value.

   ```powershell
   Set-Secret -Name epic-ado-pat -Vault EpicVault
   ```

   To rotate the PAT, run the same command again.

3. Create `$HOME\.epic\launch-mcp.ps1`.

   ```powershell
   $ErrorActionPreference = 'Stop'

   $pat = Get-Secret -Name epic-ado-pat -Vault EpicVault -AsPlainText
   if ([string]::IsNullOrEmpty($pat)) { throw 'epic: no PAT found in the vault' }
   $env:EPIC_ADO_PAT = $pat

   & 'C:\absolute\path\to\Epic.Mcp.Host.exe' @args
   exit $LASTEXITCODE
   ```

4. In your MCP client, set the command to `pwsh` and the arguments to `-NoProfile`, `-File` and the absolute path of the script.

Keep the script in a folder that only your account can write to. Another user who can edit the script can read the PAT.

## Linux

Linux desktops provide the freedesktop Secret Service. GNOME Keyring, KDE Wallet and KeePassXC all implement it. The `secret-tool` command is the client.

1. Install `secret-tool`.

   - Debian or Ubuntu: `sudo apt install libsecret-tools`
   - Arch: `sudo pacman -S libsecret`. Also install a keyring daemon, such as `gnome-keyring`, if you have none.

2. Add the PAT. The tool prompts for the value.

   ```sh
   secret-tool store --label='Epic Azure DevOps PAT' service epic-ado-pat account "$USER"
   ```

   To rotate the PAT, run the same command again. It replaces the existing item.

3. Create `~/.epic/launch-mcp`.

   ```sh
   #!/bin/sh
   set -eu

   EPIC_ADO_PAT="$(secret-tool lookup service epic-ado-pat account "$USER")"
   if [ -z "$EPIC_ADO_PAT" ]; then
       echo "epic: no PAT found in the keyring" >&2
       exit 1
   fi
   export EPIC_ADO_PAT

   exec "/absolute/path/to/Epic.Mcp.Host" "$@"
   ```

4. Restrict the script, then set it as the `command` in your MCP client.

   ```sh
   chmod 700 ~/.epic/launch-mcp
   ```

`secret-tool` needs a running D-Bus session and an unlocked keyring. A desktop login normally provides both. Over plain SSH or on a headless server the lookup fails.

### Headless hosts: `pass`

On a host with no Secret Service, use [`pass`](https://www.passwordstore.org/). It stores GPG-encrypted files. Install it with `sudo apt install pass` or `sudo pacman -S pass`, and create a GPG key first.

```sh
pass insert epic/ado-pat
```

In the launcher, replace the lookup line with:

```sh
EPIC_ADO_PAT="$(pass show epic/ado-pat)"
```

`gpg-agent` asks for your passphrase on the first read, and then caches it for a while. A launch with no terminal or pinentry program available fails.

## macOS

macOS stores the token in the Keychain. The `security` tool is built in.

1. Add the PAT. Leave the value off the command. The tool prompts for it and does not echo it.

   ```sh
   security add-generic-password -a "$USER" -s epic-ado-pat -w
   ```

   To rotate the PAT, add `-U` to update the existing item.

2. Create `~/.epic/launch-mcp`.

   ```sh
   #!/bin/sh
   set -eu

   EPIC_ADO_PAT="$(security find-generic-password -a "$USER" -s epic-ado-pat -w)"
   export EPIC_ADO_PAT

   exec "/absolute/path/to/Epic.Mcp.Host" "$@"
   ```

3. Restrict the script to your user.

   ```sh
   chmod 700 ~/.epic/launch-mcp
   ```

4. Set `~/.epic/launch-mcp` (as an absolute path) as the `command` in your MCP client.

To start the Workspace UI with the same PAT, use a second script that exports the variable in the same way and ends with:

```sh
exec pwsh -NoProfile -File "/absolute/path/to/epic-mcp/epic.ps1" workspace -Database "$HOME/.epic/data/epic.db" "$@"
```

Keychain can ask for approval the first time a program reads the item. Choose **Always Allow** only for `security`.

## Check the result

After you restart your client, call `workspace_catalog` and fetch a work item or pull request report. If the call fails with an authentication error, run the lookup command from the launcher in a terminal. Check that it prints a value, and that the PAT has not expired. Do not paste the PAT into an issue report. Epic logs name the variable but never its value.

These steps use the standard tools of each platform. They have not been tested on every distribution.
