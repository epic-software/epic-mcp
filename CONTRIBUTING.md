# Contribute to Epic MCP

Report reproducible bugs with expected behavior, actual behavior, versions, and sanitized logs. For a substantial change, open an issue before writing the implementation. Use the [security policy](SECURITY.md) for sensitive reports.

## Build and test

Install Git, [the pinned .NET SDK](global.json), PowerShell 7 or later, and Node.js 24 or later. Run from the repository root:

```powershell
./epic.ps1 doctor
dotnet build Epic.slnx
./epic.ps1 test
```

Use `./epic.ps1 test -Suite integration` for published-host changes and `-Suite all` for all suites. See the [testing guide](tests/README.md) for narrower commands and evidence.

## Commit messages

Use a Conventional Commit header for the PR title, such as `fix: preserve release metadata` or `feat(cli): add a beta option`. Epic uses the title by default when squash-merging; individual commits on the branch do not need this format. For a breaking change, use `!` before the title's colon, for example `feat(api)!: remove legacy endpoint`.

## GitHub Actions

When adding or updating a GitHub Action, check the upstream releases for the latest stable version supported by the workflow's runner. Pin the full commit SHA and note its version in a comment.

## Open a pull request

1. Branch from `main` and keep the change focused.
2. Add or update tests and docs. Follow the [contributor reference](docs/contributor-reference.md) for C# style, module boundaries, and acceptance evidence.
3. Explain the change and how you verified it. Link the related issue and call out any checks you couldn’t run.

[Command reference](scripts/README.md) · [MCP tool reference](docs/mcp-tool-reference.md) · [Release maintenance](docs/release-maintenance.md)
