# Store provider tokens in macOS Keychain

Epic reads provider tokens from the host process environment. On macOS, you can use a launcher to read a token from Keychain and pass it to Epic. This keeps that token out of the launcher file and client configuration. For Windows and Linux, see [terminal setup](provider-access.md#terminal-setup-on-windows-and-linux).

Start with an existing Epic stdio registration. This example uses an Azure DevOps PAT. For GitHub, use `EPIC_GITHUB_TOKEN` in the launcher and `epic-github-token` as the Keychain item name in each command. See [provider access](provider-access.md) for token scopes.

## Store the token and create the launcher

1. Create a new item with `-T ""` so Keychain does not automatically trust the `security` tool that creates it. Keep `-w` last so Keychain prompts for the token.

   ```sh
   security add-generic-password -a "$(id -un)" -s epic-ado-pat -T "" -w
   ```

2. Create a private directory for the launcher.

   ```sh
   mkdir -p "$HOME/.epic" && chmod 700 "$HOME/.epic"
   ```

3. Save this script as `~/.epic/launch-mcp`. Replace `/absolute/path/to/original-command` with the command in your existing registration, such as the packaged `Epic.Mcp.Host` or the `dotnet` executable in the example below.

   ```sh
   #!/bin/sh
   set +x
   set -eu

   account=$(/usr/bin/id -un)
   if ! EPIC_ADO_PAT=$(/usr/bin/security find-generic-password -a "$account" -s epic-ado-pat -w) ||
       [ -z "$EPIC_ADO_PAT" ]; then
       printf '%s\n' 'Epic could not read a nonempty provider token from Keychain.' >&2
       exit 1
   fi
   export EPIC_ADO_PAT

   exec '/absolute/path/to/original-command' "$@"
   ```

4. Make the launcher executable.

   ```sh
   chmod 700 ~/.epic/launch-mcp
   ```

5. In the same registration, replace the command with the absolute path to the launcher. Keep the server name, original arguments, and non-secret settings such as `EPIC_DATABASE`, `MCP_MODULES`, and `EPIC_PROVIDER_CREDENTIAL_SCOPES`. Remove only the stored token setting supplied by this launcher.

   For example, a Codex registration for a published DLL starts with this command and argument.

   ```toml
   [mcp_servers.epic]
   command = "/usr/local/share/dotnet/dotnet"
   args = ["/Users/sam/Epic/Epic.Mcp.Host.dll"]
   env = { MCP_MODULES = "reviews,workspace-catalog", EPIC_DATABASE = "/Users/sam/.epic/epic.db" }
   ```

   After putting `/usr/local/share/dotnet/dotnet` in the launcher's `exec` line, change the command as shown below. Keychain may ask for permission at every launch before Epic can respond. If you need longer than [Codex’s default 10 seconds](https://learn.chatgpt.com/docs/extend/mcp?surface=cli), allow 60 seconds with the optional timeout shown here.

   ```toml
   [mcp_servers.epic]
   command = "/Users/sam/.epic/launch-mcp"
   startup_timeout_sec = 60
   args = ["/Users/sam/Epic/Epic.Mcp.Host.dll"]
   env = { MCP_MODULES = "reviews,workspace-catalog", EPIC_DATABASE = "/Users/sam/.epic/epic.db" }
   ```

If Keychain asks for access, check that the request is for the intended item and grant access for that lookup only. A persistent grant to `security` applies to the command-line tool and can also be used by other callers of that tool. [Apple's Keychain access guide](https://support.apple.com/en-euro/guide/keychain-access/kyca1243/mac)

## Verify the setup

Check that Keychain returns a nonempty value. This command reports whether the lookup worked and keeps the token out of terminal output.

```sh
(
    set +x
    if token=$(/usr/bin/security find-generic-password -a "$(id -un)" -s epic-ado-pat -w) &&
        [ -n "$token" ]; then
        printf '%s\n' 'Keychain token found.'
    else
        printf '%s\n' 'Could not read a nonempty Keychain token.' >&2
        exit 1
    fi
)
```

Restart your client and [verify provider access](provider-access.md#verify-provider-access) with a read-only request for private data.

## Upgrade a packaged host

Keep the client’s `command` pointing to the launcher. Installer updates keep the same `current` path. When you [update a manual archive](install/manage.md#update-a-manual-archive), change the `Epic.Mcp.Host` path in the launcher’s `exec` line and set `EPIC_DATABASE` in each registration to the prepared copy. Restart the client and repeat the [private provider check](provider-access.md#verify-provider-access).

## Rotate an existing token

If you created the item with an earlier guide or chose **Always Allow**, open the item in Keychain Access. Under **Access Control**, require confirmation before allowing access and remove `security` from the list of applications that always have access. Save the changes.

The following command updates the token on an existing item without changing its access settings. Keep `-w` last and restart your client after the update.

```sh
security add-generic-password -a "$(id -un)" -s epic-ado-pat -U -w
```
