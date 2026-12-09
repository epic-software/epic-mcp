# Install Epic on Apple Silicon

Epic is available for Apple Silicon as a public beta. Install it manually; the Linux installer does not run on macOS. You don't need the .NET SDK.

1. Choose a [public beta release](https://github.com/epic-software/epic-mcp/releases) that includes `epic-osx-arm64.tar.gz`. Download the archive from that release. Download the matching `.sha256` file and [verify the download](install/verify.md) before extracting.
2. In Bash, open the download folder and run:

   ```bash
   install_dir=$(mktemp -d "$HOME/epic-mcp.XXXXXX")
   tar -xzf epic-osx-arm64.tar.gz -C "$install_dir" && cd "$install_dir"
   ```

3. [Prepare a fresh database](install/local-mcp.md#prepare-a-fresh-database). If you already use Epic, follow [Update a manual archive](install/manage.md#update-a-manual-archive) instead. Keep the database outside the archive folder.
4. [Connect your agent](install/README.md#connect-your-agent) using the absolute paths for the extracted `Epic.Mcp.Host` and your prepared database. Ask it to **list your Epic workspaces** to check the connection.

These packages are for ARM64, not Intel Macs. If macOS prevents an executable from opening, don't disable its security controls. See [Troubleshooting](install/troubleshooting.md).
