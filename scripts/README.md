# Epic commands

- Start with `pwsh ./epic.ps1`. Help never changes an installation.
- Use the release installer for a downloaded release. Use `epic.ps1` for a source checkout.
- Stop Epic clients before setup, updates or database preparation. Database copies can include committed WAL pages; activation still needs exclusive ownership of the files.

## Source workflows

| Task | Command | Reason |
| --- | --- | --- |
| Check prerequisites | `./epic.ps1 doctor` | Catch missing tools before publishing |
| First setup | `./epic.ps1 setup` | Publish, prepare a database copy, verify stdio and print registration together |
| Setup and register | `./epic.ps1 setup -Register -Name epic` | Make client configuration an explicit choice |
| Select a database | `./epic.ps1 setup -Database /absolute/path/epic.db` | Keep each client on the same file |
| Update from this checkout | `./epic.ps1 update -Name epic` | Read the registered database and verify a candidate before selection |
| Select a previous build | `./epic.ps1 update -Name epic -Build artifacts/dev-tools/<directory>` | Reuse the same verification and schema checks |
| Publish for another caller | `./epic.ps1 publish -Output artifacts/new-package` | Avoid stale binaries by requiring an empty directory |
| Publish a release bundle | `./epic.ps1 publish -Runtime win-x64 -Output artifacts/new-release` | Use the shared runtime and include the database tool |
| Check everything | `./epic.ps1 test -Suite all` | Run .NET, integration, frontend tests/builds, browser tests and installer/source-update checks |
| Check default .NET behavior | `./epic.ps1 test` | Avoid package preparation during the normal development loop |
| Check published hosts | `./epic.ps1 test -Suite integration` | Build once and verify the prepared executables |
| Check one boundary | `./epic.ps1 test -Suite scripts` | Exercise installation and update failures with real packaged database tooling |
| Prepare a database explicitly | `./epic.ps1 database -Build artifacts/new-package -Database /absolute/epic.db` | Use the selected binary's migration policy |
| Back up a database online | `./epic.ps1 backup -Database /absolute/epic.db -Output artifacts/backup.db` | Preserve committed WAL pages and atomically claim the destination for one complete snapshot |
| Open a browser view | `./epic.ps1 workspace`, `./epic.ps1 index` or `./epic.ps1 designer` | Resolve the selected build instead of remembering a host DLL path |

- The [test execution contract](../tests/README.md) owns suite boundaries, package preparation, configuration and evidence. `test` now defaults to the .NET suite; use `-Suite all` for full verification.
- Source workflows need PowerShell 7, the SDK pinned in `global.json` and Node 24 or later. Browser checks install Chromium. `doctor` also checks npm and Git.
- On Unix, select a backup destination on a filesystem that supports hard links. The database tool uses a hard link to give one completed snapshot the requested filename without replacing another backup.
- For a source checkout, start with [Contributing](../CONTRIBUTING.md#build-and-test). Every named development registration has its own pointer at `artifacts/dev-tools/<name>/current.txt`. Use the same `-Name` for setup, update and browser/database commands.
- `-Build` selects a prepared publish directory. Source setup and updates restrict candidates to this checkout's `artifacts` directory.
- Setup and updates use the packaged database tool, not `dotnet ef`. EF tooling remains for authoring migrations.
- Keep credentials in the launching environment or your MCP client. See [provider access](../docs/provider-access.md).

## Release installation

For a regular install, start with the [Quick Start](../README.md#quick-start) and [client tutorials](../docs/install/README.md). This section documents installer behavior for contributors.

- Public bootstrap URLs remain `scripts/install.ps1` and `scripts/install.sh`. Both are standalone files because a first install has no checkout.
- Windows needs x64 PowerShell. `install.sh` supports Linux x64 and macOS Apple Silicon (arm64). New packages require [shared runtimes](../docs/install/local-mcp.md#check-the-runtime). On Windows, install both .NET Runtime 11 and ASP.NET Core Runtime 11 (x64). Older self-contained packages still work. Both POSIX platforms need `curl`, `tar` and Python 3. Signed-manifest verification also needs OpenSSL. Intel macOS and other architectures are not supported.
- Run the same installer again to update. An unchanged version and the same recorded database skip the download.
- Beta numbering starts at `.1` for each `major.minor.patch` series and increments the highest published beta in that series. Before the first stable release the default series is `0.0.1`. After that, the largest Conventional Commit change since the latest stable tag chooses the series: `fix:` is patch, `feat:` is minor, and a breaking `!` header or `BREAKING CHANGE:` footer is minor while the latest stable version is `0.x`, and major from `1.0.0` onward. If no commit indicates a bump, use the next patch. Set the GitHub Actions repository variable `EPIC_BETA_BASE` (for example `2.0.0`) to start a new minor or major series. Clear it or choose a newer series after promoting that version to stable.
- The default is the latest stable release. For beta, run the downloaded script with `-Beta` (Windows) or `--beta` (Linux or macOS). To pin a release, use `-Version v0.0.1-beta.1` or `--version v0.0.1-beta.1` instead. Explicit historical `main-N-N` tags still work. You can set the database path with `-Database` or `--database`.
- Keep the beta opt-in when updating a beta installation. Moving to a version that predates your database may require restoring the matching database backup.
- A fresh install defaults to the per-user `Epic/epic.db`. Updates reuse the path in `current/DATABASE`. If the record or database is missing or invalid, restore it or supply the intended absolute path. An explicit `-Database` or `--database` takes precedence over `EPIC_DATABASE`, and both override the record. The printed registration command includes its absolute path.
- Run the downloaded script in a terminal to choose a client and set it up. `-Client` (Windows) or `--client` (Linux or macOS) with `codex`, `claude`, or `junie` prints manual setup, and `skip` installs only Epic. CI and redirected input/output default to printing the Codex command. See the [client tutorials](../docs/install/README.md#connect-your-agent).
- Keep the database outside the binary installation directory so replacing binaries cannot move or delete module data.
- [Public installers](../ONBOARDING.md#use-the-public-installer) download the script before starting it. Do not pipe a partially downloaded script to a shell.
- The beta workflow adds `install.ps1` and `install.sh` with `.sha256` files, copied from the released commit, to each beta. Promotion copies them to the stable release. Older releases have none, so the bootstrap commands keep downloading from `main` until a stable release carries them.
- The Linux installer gives only the current user access to its installation directory, the database and the retained database backups. It also removes group and other access from an existing installation directory, database and `<database>.previous-*` backups. It leaves the mode of an existing database directory unchanged.

## Build and test a release package

The beta workflow publishes packages that use an installed ASP.NET Core runtime. To build the same format locally, publish for your platform without `-SelfContained`. For example, on Linux x64:

```bash
pwsh -NoLogo -NoProfile -File ./epic.ps1 publish -Runtime linux-x64 -Output artifacts/shared-runtime
DOTNET_ROOT=/path/to/aspnetcore-runtime node scripts/release/smoke-package.mjs artifacts/shared-runtime
```

For this Linux x64 example, point the root at an ASP.NET Core Runtime 11 x64 installation. An SDK is not required to run the package. Match the runtime architecture to the package. The installer probes the signed and verified package before it starts a database upgrade. The interactive installer can offer both runtimes through WinGet on Windows, or the ASP.NET Core runtime package through a configured apt feed on Linux. Without a terminal, an available package, or on other platforms, install it yourself from [Microsoft's .NET downloads](https://dotnet.microsoft.com/download/dotnet/11.0) before continuing.

A manual run of the beta workflow builds the same packages without publishing a release. Select **bundle_runtime** to build self-contained artifacts for comparison.

## Update guarantees and recovery

- Download, checksum and bundle validation finish before activation.
- The Windows installer checks the Authenticode signature of every Epic binary before it runs the packaged database tool. Each needs a valid, timestamped signature from the publisher the installer names. Third-party files in the bundle are covered by the checksum only. Linux and macOS archives carry no publisher signature.
- Database preparation runs against a SQLite backup in a temporary directory beside the database. A migration failure leaves the active database unchanged.
- Source updates also initialize MCP and check Workspace, Reviews and Index against that candidate database.
- Activation replaces the database and then the binary directory or development pointer. A caught activation failure restores the previous files.
- A successful update retains the old database as `<database>.previous-<unique-id>` and prints its path. Source updates also print the old build selection. Keep these together if recovery is needed.
- The Reviews UTC upgrade requires the packaged database preparation tool. It preserves timestamp instants and stores them in UTC; it does not preserve the original display offsets. Do not use a direct EF migration or script for this upgrade. If preparation stops, retry against the same database copy with the matching build. For downgrade recovery, keep the previous binary and its matching pre-upgrade database together.
- Older binaries cannot automatically downgrade a newer schema. Selecting a previous build can fail its schema check. Restore a matching database backup only after stopping clients and deciding how to retain any newer data.
- Stop all Epic clients before updating, even if there are no SQLite WAL or SHM files. The installers reject remaining sidecars or locked files as a safeguard, not as a way to detect every running client. Use `./epic.ps1 backup` instead of copying the database file while Epic is running.
- Concurrent release installs are rejected with an installation lock. After a crashed installer, stop Epic and remove the printed lock directory before retrying. Local updates use an OS file lock released when the process exits.
- Activation spans two paths. It is not a power-loss-safe transaction. If the process or machine stops during activation, recover from the `.previous-*` binary directory and printed database backup, then retry.
- GitHub release access and Windows signing still depend on repository visibility and the production signing environment. No live release is published by local verification.

## Ownership

| Path | Owner | Why it exists |
| --- | --- | --- |
| `epic.ps1` | Contributor commands | One discoverable interface and one check dispatcher |
| `scripts/install.*` | Public installation | Bootstrap without a source checkout or SDK |
| `scripts/build/` | Package production | One publisher used by development, process tests and releases |
| `scripts/dev/` | Local client lifecycle | Candidate verification, named selection and stdio tracing |
| `scripts/browser/` | Browser bridge | Shared Workspace and Index transport |
| `scripts/release/` | Release verification | Package smoke test and signing inventory |
| `scripts/tests/` | Test orchestration and tooling acceptance | Prepare process packages explicitly and exercise installation failures |
| `src/Epic.Database.Migrations/` | Schema policy and backup | One implementation shared by installation, source setup and tests |

- The PowerShell and POSIX bootstraps repeat their small platform-specific activation sequence. A shared downloaded script framework would add another bootstrap dependency. Database semantics stay in C#.
- The database executable is an outer maintenance adapter. Application and domain projects gain no dependency on it. The MCP host still validates readiness without migrating on startup.
- The numbered `epic-dev-tools.ps1` menu, `scripts/Test-Epic.ps1` and former flat helper paths are removed. These are breaking command and launcher-path changes. Re-register source clients using `setup` output. Existing encrypted launcher wrappers need the new trace path and `--current=<name>` argument.
- Older release bundles without the database executable fail bundle validation. The new installers require a release produced by the updated publisher.

- A named source update verifies the app views and tools selected by the registration. A Designer-only registration can update with its existing module selection.

## Automatic beta builds

Automatic betas only build when a push to main includes a Conventional Commit of type `fix`, `feat`, or `perf`. Docs, chores, and other changes are included in the next eligible release. Manual builds still produce test artifacts without publishing.

## Sources

- [Command entry point](../epic.ps1)
- [Installer checks](tests/Test-Installer.ps1)
- [Development workflow checks](tests/Test-Development.ps1)
- [Beta release workflow](../.github/workflows/beta-release.yml)
- [Stable promotion workflow](../.github/workflows/production-release.yml)
- [Database tool](../src/Epic.Database.Migrations/Program.cs)
