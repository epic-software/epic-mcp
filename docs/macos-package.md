# Install Epic on Apple Silicon

Epic is available for Apple Silicon as a public beta. Install it manually; the Linux installer does not run on macOS. You don't need the .NET SDK.

1. Choose a [public beta release](https://github.com/epic-software/epic-mcp/releases) that includes `epic-osx-arm64.tar.gz`. Download the archive from that release. If the release lists a signed manifest, [verify it](#verify-a-signed-release) before extracting. Otherwise, download the matching `.sha256` file and [check the checksum](install/verify.md).
2. In Bash, open the download folder and run:

   ```bash
   install_dir=$(mktemp -d "$HOME/epic-mcp.XXXXXX")
   tar -xzf epic-osx-arm64.tar.gz -C "$install_dir" && cd "$install_dir"
   ```

3. [Prepare a fresh database](install/local-mcp.md#prepare-a-fresh-database). If you already use Epic, follow [Update a manual archive](install/manage.md#update-a-manual-archive) instead. Keep the database outside the archive folder.
4. [Connect your agent](install/README.md#connect-your-agent) using the absolute paths for the extracted `Epic.Mcp.Host` and your prepared database. Ask it to **list your Epic workspaces** to check the connection.

These packages are for ARM64, not Intel Macs. If macOS prevents an executable from opening, don't disable its security controls. See [Troubleshooting](install/troubleshooting.md).

## Verify a signed release

If the release includes a signed manifest, download `epic-release.json` and `epic-release.json.sig` from the same release as the archive. Open the download folder in Bash. With `openssl` and `jq` available, download Epic's verifier and run it with the exact release tag:

```bash
curl -fsSLo verify-macos-release.sh https://raw.githubusercontent.com/epic-software/epic-mcp/main/scripts/release/verify-macos-release.sh &&
  bash ./verify-macos-release.sh RELEASE_TAG
```

Replace `RELEASE_TAG` before running the second command. If verification fails or either manifest file is missing, don't extract the package.
