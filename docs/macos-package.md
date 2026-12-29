# Install Epic on Apple Silicon

Use a native ARM64 terminal on an Apple Silicon Mac. Packages marked `ASP.NET-CORE-RUNTIME` need the [arm64 ASP.NET Core Runtime 11](install/local-mcp.md#check-the-runtime). Intel Macs are unsupported.

For an existing installation, start with [Update or recover Epic](install/manage.md). For a first install, choose a [release](https://github.com/epic-software/epic-mcp/releases) that includes `epic-osx-arm64.tar.gz`.

## Use the installer

Run the [Bash beta installer](../ONBOARDING.md#use-the-public-installer) with `curl`, `tar`, and Python 3 available. It selects the Apple Silicon archive automatically. To install a specific release, replace `--beta` with `--version TAG` using its exact tag. Follow the installer prompts and [check your connection](../README.md#3-check-it-works).

## Install manually

1. Download `epic-osx-arm64.tar.gz` from your chosen release. Download the matching `.sha256` file and [verify the download](install/verify.md) before extracting.
2. In Bash, open the download folder and run:

   ```bash
   install_dir=$(mktemp -d "$HOME/epic-mcp.XXXXXX") &&
     tar -xzf epic-osx-arm64.tar.gz -C "$install_dir" && cd "$install_dir"
   ```

3. [Prepare a fresh database](install/local-mcp.md#prepare-a-fresh-database). If you already use Epic, follow [Update a manual archive](install/manage.md#update-a-manual-archive) instead. Keep the database outside the archive folder.
4. [Connect your agent](install/README.md#connect-your-agent) using the absolute paths for the extracted `Epic.Mcp.Host` and your prepared database. Ask it to **list your Epic workspaces** to check the connection.

## If Gatekeeper blocks Epic

The checksum confirms that the archive matches the published digest. Epic's macOS release workflow does not sign with an Apple Developer ID or notarize the package. If macOS blocks the host or migration tool, stop and leave Gatekeeper enabled. [Report the release tag and exact warning](https://github.com/epic-software/epic-mcp/issues) and use a release your Mac allows.
