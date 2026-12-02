# Contributing

For a bug, please open an issue with steps to reproduce, expected and actual behavior, and relevant versions. For a substantial change, open an issue first so the approach can be discussed.

1. Create a branch from `main` and keep the change focused.
2. Follow the setup and verification commands in the [README](README.md). Use `./epic.ps1 test` for the default .NET checks, `-Suite integration` for published hosts and `-Suite all` for every check. Describe anything you could not run.
3. Add or update tests and documentation where the behavior changes.
4. Open a pull request explaining the problem, the change, and how you verified it. Link the related issue when there is one.

Do not include credentials, private data, or sensitive reports in issues, pull requests, logs, or test fixtures.

## Commit messages

Use a Conventional Commit header for the PR title, such as `fix: preserve release metadata` or `feat(cli): add a beta option`. Epic uses the title by default when squash-merging; individual commits on the branch do not need this format. For a breaking change, use `!` before the title's colon, for example `feat(api)!: remove legacy endpoint`.

## C# conventions

- Follow [Microsoft's C# conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions), with repository `.editorconfig` settings as the local policy. Apply formatting to changed files so unrelated code stays reviewable.
- Production assemblies may grant friend access only to repository test projects under `tests/` that declare `<IsTestProject>true</IsTestProject>`. Use documented public contracts for collaboration between production assemblies. Test public behavior through owned ports, registered composition, controlled transports and SQL contracts. Keep implementation helpers and storage rows private. [The compiled assembly check](tests/Epic.Architecture.Tests/LayeringTests.cs) enforces this for every production project.
- Keep dependency direction and test requirements aligned with [module dependency checks](tests/Epic.Architecture.Tests/LayeringTests.cs). Use behavioral tests for workflows and dependency checks for architecture.
- New fields follow [Microsoft's naming conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/identifier-names): `_camelCase` for private instance fields and `s_camelCase` for static fields. Keep the existing behavior-oriented test method names.

- The process project is outside the default solution. Run its formatting and restore checks explicitly as documented in the [test execution contract](tests/README.md).
- Verify changed C# files with `dotnet format style Epic.slnx --no-restore --verify-no-changes --diagnostics IDE1006 IDE0011 IDE0005 IDE0008 --severity info --include <changed-files>`. Verify whitespace separately with `dotnet format whitespace`.
- For browser behavior, install both frontend dependency sets, then run `npx playwright install chromium` and `npm run test:browser` in `src/web-app`. The fixtures exercise production components and the CI matrix runs them on Windows and Ubuntu.

## .NET acceptance verification

- Use `dotnet test --project tests/Epic.Reviews.Tests/Epic.Reviews.Tests.csproj -c Release` for the module-owned Reviews catalog. Use `./epic.ps1 test -Suite dotnet` for the default solution, `./epic.ps1 test -Suite integration` for published hosts and `./epic.ps1 test -Suite all` for all repository checks. See the [test execution contract](tests/README.md).
- The pinned SDK selects Microsoft.Testing.Platform in `global.json`. Test projects import [TestProject.props](tests/TestProject.props), use xUnit v3 and load the shared [runner configuration](tests/testconfig.json). VSTest package references and its logger flags are removed.
- Add method-level `EpicRequirement` metadata to every Reviews acceptance case and synchronize [versioned acceptance catalog](tests/Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json). The compiled coverage case rejects missing rules and unknown IDs. Keep business assertions in the case; share resource setup, concise command defaults, published outbound fakes and fault coordination.
- Set `EPIC_TEST_EVIDENCE_ROOT` to an absolute artifact directory to retain compiled requirement metadata. Run with `--report-trx --results-directory <directory> --results-directory-layout per-module` to preserve each test executable's results.
- The retained suites suppress the newly introduced `xUnit1051` diagnostic during runner migration because their cancellation cases have existing timing contracts. The Reviews suite does not suppress it. Revisit a legacy case's token when changing that case, with its requirement and affected suite.
- Runner selection and configuration follow [Microsoft's native MTP commands](https://learn.microsoft.com/dotnet/core/tools/dotnet-test-mtp) and [xUnit's testconfig contract](https://xunit.net/docs/config-testconfig-json).
