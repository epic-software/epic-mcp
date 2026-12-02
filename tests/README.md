# Test execution contract

- Keep the normal development loop independent of package publication and external Epic host processes.
- Run the published-host boundary explicitly so preparation time, execution time and failures remain visible.
- Preserve workflow assertions and requirement identities when moving cases between suites.

## Commands

| Command | Scope | Reason |
| --- | --- | --- |
| `dotnet test` | Projects in the root `Epic.slnx` | Default discovery cannot enter the process stage. |
| `./epic.ps1 test` | The default .NET solution | One contributor entry point for normal checks and per-module TRX reports. |
| `./epic.ps1 test -Suite dotnet` | The default .NET solution | Explicit selection of the same normal checks. |
| `./epic.ps1 test -Suite integration` | Prepare packages and run `Epic.Process.Tests` | Verify the published executables through real host processes. |
| `./epic.ps1 test -Suite all` | Default .NET, integration, frontend, browser and installer suites | Full repository verification remains an explicit choice. |
| `./epic.ps1 test -Suite web` | Frontend tests and production builds | Verify frontend changes without publishing hosts. |
| `./epic.ps1 test -Suite browser` | Browser workflows | Verify rendered interaction through Playwright. |
| `./epic.ps1 test -Suite scripts` | Installer and source-update acceptance | Exercise activation, rollback and backup behavior. |

- `test` accepts `-Configuration Debug` or `-Configuration Release`. Debug is the default. Package preparation and process execution use the same configuration.
- This changes the default behavior of `./epic.ps1 test`: callers that need every repository check must select `-Suite all`.
- Module project references still build embedded frontend assets when their inputs change. A clean checkout needs the SDK pinned in `global.json`, Node 24 or later and PowerShell 7.

## Suite ownership

| Project | Responsibility | In the default solution |
| --- | --- | --- |
| `Epic.Domain.Tests` | Aggregate and value-object rules | Yes |
| `Epic.UnitTests` | Application ports, policies and module forwarding | Yes |
| `Epic.Connectors.Tests` | Provider contracts against controlled APIs | Yes |
| `Epic.ContractTests` | In-process MCP and SQLite adapter contracts | Yes |
| `Epic.Reviews.Tests` | Module-owned business acceptance catalog | Yes |
| `Epic.Architecture.Tests` | Dependency direction, compiled assembly ownership and default-stage boundaries | Yes |
| `Epic.Process.Tests` | Published-host startup, MCP/HTTP workflows, database tools, recovery and shutdown | No |

- The process project stays outside `Epic.slnx`. CI restores, audits and formats it and the fixture-host project explicitly.
- `CompositionCases` lives in `tests/Fixtures` because both in-process wire tests and process tests use its independent expected values.
- `RepositoryPaths` provides source discovery without bringing the process harness into structural tests.
- The split preserves process assertions; new browser policy cases verify the launched child rather than a simulated environment. A structural regression check requires the process project to remain outside the default solution.

## Index SQL query contract

- Dossier activity reads use the requested limit and an exclusive sequence cursor, with attachments from each saved revision in filename and document identity order.
- Source lookups must search by revision identity so their cost follows the requested window instead of every attachment in the index. Workspace and index filters retain ownership checks.
- Nonempty activity windows use five database reads, including workspace and head lookup. A cursor before the first revision uses only those two lookups.
- [Index query checks](Epic.ContractTests/IndexQueryTests.cs) verify these rules for full, limited, older and empty windows against SQLite query plans.

## Integration lifecycle

1. Create one owned run directory under `artifacts/integration/<run-id>`.
2. Build the process-test project and publish the production package and fixture host. All three operations share the run's build-output directory, so common projects can be reused while the published packages stay separate.
3. Record the prepared configuration and platform. Run the process project with `--no-build` and `EPIC_TEST_PACKAGE_ROOT` selecting those packages.
4. Preserve results, timings and workspaces after execution. Package, host and test failures propagate as a failed command.

- `PreparedPackages` validates files, configuration, platform and matching Epic assemblies before any case starts. It performs no publication and never deletes the packages.
- Cases retain their existing serialized collection. Each host and database uses unique paths or ports; mutable work stays outside the package directories.
- Host stderr and failed-start stdout/stderr are retained beside the case's work files. No persistent package cache is selected automatically.
- Direct process-project execution without preparation fails with the command needed to prepare it.

## Prepared packages and IDE runs

- Run `./epic.ps1 test -Suite integration` first. The command prints its run directory.
- Set `EPIC_TEST_PACKAGE_ROOT` to that run's absolute `packages` path and `ArtifactsPath` to its absolute `build` path in the test runner environment.
- Select the matching build configuration. Run the selected process cases from the IDE, or use `dotnet test --project tests/Epic.Process.Tests/Epic.Process.Tests.csproj --no-build`.
- Prepare a new run after source changes. Configuration and assembly checks reject a package that differs from the executing test build.
- Keep prepared paths under this checkout's `artifacts/integration` directory so work files remain inside the owned run.

## Evidence and CI

| Path | Evidence |
| --- | --- |
| `artifacts/test-results/` | Default-suite per-module TRX reports from `epic.ps1`. |
| `artifacts/integration/<run-id>/timings.json` | Status, configuration, preparation seconds, execution seconds and failure phase. |
| `artifacts/integration/<run-id>/logs/` | Build, production publish, fixture publish and test execution output. |
| `artifacts/integration/<run-id>/results/` | Process-suite TRX reports. |
| `artifacts/integration/<run-id>/work/` | Isolated databases, workspaces, shutdown evidence and host logs. |
| `artifacts/integration/<run-id>/packages/` | The prepared production and fixture packages, plus preparation metadata. |
| `artifacts/integration/<run-id>/build/` | Build output shared within the explicit run. |

- CI runs integration on Windows and Ubuntu in parallel with the default .NET jobs. Frontend and browser jobs remain separate.
- Integration participates in the existing reusable verification workflow. Release packaging waits for that workflow to succeed.
- CI retains timings, logs and TRX results for every integration run, plus workspaces on failure. Local run directories remain available for diagnosis and IDE execution.
- Reviews business requirements remain in their existing canonical catalog. Method-level requirement metadata follows each case to its owning suite.
- The Index Mermaid preview preserves the original SVG viewBox so a thick node outline remains visible.
- The [Designer catalog](Epic.ContractTests/Requirements/designer-business-acceptance.json) also assigns browser rules to Playwright cases. Browser runs check unfiltered discovery first so missing and unknown requirement tags fail even when the requested run filters cases. Designer browser case titles identify which tests require a tag.
- The 102-Finding ordering arrangement has a two-minute scenario deadline because each seed commits through the real storage port. Its acceptance rule covers ordering and the 100-item cap, not disk throughput.
- [Workspace access checks](Epic.Process.Tests/WorkspaceAccessTests.cs) cover launcher policy propagation and protection of existing context bindings.
- [Module ownership checks](Epic.Architecture.Tests/WorkspaceModuleTests.cs) cover settings contributions and Workspace reporting contracts. [Settings contracts](Epic.ContractTests/SettingsPageTests.cs) verify owner uniqueness across module selections.
- [Domain admission tests](Epic.Domain.Tests/IndexAdmissionTests.cs) and [evidence pinning tests](Epic.Domain.Tests/IndexTests.cs) cover retained dossier rules. [Published Changes tests](Epic.Process.Tests/RepositoryChangesTests.cs) verify the Git workflow after removal of unused domain APIs.

## Sources

- [Command dispatcher](../epic.ps1)
- [Integration stage](../scripts/tests/Test-Integration.ps1)
- [Production publisher](../scripts/build/Publish-Epic.ps1)
- [Prepared package validation](Epic.Process.Tests/PreparedPackages.cs)
- [Process harness](Epic.Process.Tests/ServerProcess.cs)
- [Default-stage regression check](Epic.Architecture.Tests/TestExecutionBoundaryTests.cs)
- [Shared wire expectations](Fixtures/CompositionCases.cs)
- [Shared source paths](Fixtures/RepositoryPaths.cs)
- [Reviews business requirements](Epic.Reviews.Tests/Requirements/reviews-business-acceptance.json)
- [CI workflow](../.github/workflows/ci.yml)
