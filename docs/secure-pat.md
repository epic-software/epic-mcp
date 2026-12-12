# Store provider tokens in macOS Keychain

Epic reads provider tokens from the host process environment. On macOS, you can use a launcher to read a token from Keychain and pass it to Epic. This keeps that token out of the launcher file and client configuration. For Windows and Linux, see [provider setup](provider-access.md) for using a trusted launching environment or a client credential store.

Start with an existing Epic stdio registration. This example uses an Azure DevOps PAT. For GitHub, use `EPIC_GITHUB_TOKEN` in the launcher and `epic-github-token` as the Keychain item name in each command. See [provider access](provider-access.md) for token scopes.

## Store the token and create the launcher

1. Store the token. Keep `-w` last so Keychain prompts for the value.

   ```sh
   security add-generic-password -a "$(id -un)" -s epic-ado-pat -w
   ```

2. Open your client's existing Epic registration and note its command and arguments. Create `~/.epic/launch-mcp` in a directory only your account can write to. Replace `/absolute/path/to/original-command` with the registered command. For a packaged install, this is the path to `Epic.Mcp.Host`. For a source setup, use the existing Node executable and keep its arguments in the registration.

   ```sh
   #!/bin/sh
   set +x
   set -eu

   account=$(/usr/bin/id -un)
   if ! EPIC_ADO_PAT=$(/usr/bin/security find-generic-password -a "$account" -s epic-ado-pat -w) ||
       [ -z "$EPIC_ADO_PAT" ]; then
       printf '%s\n' 'Epic could not read a nonempty Azure DevOps token from Keychain.' >&2
       exit 1
   fi
   export EPIC_ADO_PAT

   exec '/absolute/path/to/original-command' "$@"
   ```

3. Make the launcher executable.

   ```sh
   chmod 700 ~/.epic/launch-mcp
   ```

4. In the same registration, replace the command with the absolute path to the launcher. Keep the server name, original arguments, and non-secret settings such as `EPIC_DATABASE`, `MCP_MODULES`, and `EPIC_PROVIDER_CREDENTIAL_SCOPES`. Remove only the stored token setting supplied by this launcher.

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

Restart your client. If your registration enables `workspace_catalog`, call it on that server to verify that the host opens the expected workspace catalog. To verify provider authentication, use the same server to make a read-only request for a known private resource on the provider you configured, such as a work item or pull request report.

If you replace the stored token, update the same item with `-U` before the trailing `-w`, then restart your client.

```sh
security add-generic-password -a "$(id -un)" -s epic-ado-pat -U -w
```
