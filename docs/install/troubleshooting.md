# Troubleshoot Epic setup

## My agent doesn't see Epic

- Start a new agent session. Check the client's MCP settings for an enabled `epic` entry. If you skipped the picker or it couldn't register the client, follow the [manual tutorial](README.md#connect-your-agent).
- Use a full path to the executable and to the database. The agent must be able to access both where it runs. A Windows install cannot serve a client in WSL using the Windows paths from these guides.
- If an `epic` entry already exists, check whether it's pointing to an older install before changing it.

## I see an empty list of workspaces

If Epic returned the list successfully, your agent is connected. Ask **Open Epic** in a client that supports MCP Apps, then create a workspace and choose a Git checkout. A text-only client can still call Epic tools. [Open a workspace](../client-setup.md#open-a-workspace)

## I can't open a hosted pull request

Connecting Epic doesn't connect GitHub or Azure DevOps. Follow [Provider access](../provider-access.md) only if you need hosted work. Never paste tokens into a bug report.

## The install or update didn't finish

- Check that you picked the package for your operating system and CPU. On Apple Silicon, use the [manual macOS guide](../macos-package.md). Don't bypass OS or signature warnings.
- On macOS, a matching archive checksum does not mean Apple notarized the executable. If Gatekeeper blocks it, don't bypass the warning. Note the release tag and the exact message when asking for help.
- If the message says your database was prepared by a newer release, use that release or [restore its matching backup](manage.md). Don't delete the database to get past the error.
- If you still need help, [open an issue](https://github.com/epic-software/epic-mcp/issues). Include the Epic release tag, OS and CPU, agent name and version, what you ran, and the exact error with private paths and secrets removed.
