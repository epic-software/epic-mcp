| Field | Value |
|---|---|
| Feature | Epic MCP baseline |
| Document | Testing |
| Last updated | 2026-11-02 15:32:34 +01:00 |
| Time zone | Europe/Berlin, UTC+01:00 |
| Purpose | Own test boundaries, fixture intent and the deliberate coverage limits. |
| Scope | All three C# suites; the TypeScript application is outside this behavioral change. |
| Authority | Local source and recorded checks; no business or deployment sign-off |

# Epic baseline testing

## Boundaries

| Suite | Real subject | Controlled dependency | External resource |
|---|---|---|---|
| Epic.UnitTests | Parser, feature validator, permission policy, services and optional pipeline | Application-owned analyzer, evaluator and repository ports; SDK limiter core | None |
| Epic.ContractTests | Roslyn and SQLite adapters; production module registration and MCP SDK | Caller-owned streams and independent JSON framing | Temporary SQLite files; no sockets |
| Epic.Architecture.Tests | Published host, loader and selected modules in fresh processes | First-party failure modules and private-version fixtures | Stdio, loopback HTTP and isolated storage |

- Test names follow Method_Scenario_ExpectedOutcome.
- Method-level Requirement traits link compiled tests to [canonical anchors](epic-requirements.md). Boundary traits identify the owning suite.
- Case inputs and expected wire names are independent of implementation algorithms. Random values isolate files or ports, not semantic payload fields.
- Application doubles reject null registration/evaluation requests and unexpected calls. Blocked completion proves the caller waits. Linked caller tokens prove forwarding.
- The SDK limiter double overrides AttemptAcquireCore and AcquireAsyncCore. It checks the synchronous invocation core rather than timing a convenience overload.
- Contract transport tests use the SDK client and production module registration. Their test-owned JSON stream transport independently frames and projects wire messages.
- Process startup waits for the structured readiness event. File evidence waits for watcher events. Neither path uses a polling sleep.
- The test-only IPC gate does not expose production diagnostics by default.

## Test intent

| Area | Observable regression pinned |
|---|---|
| Selection and feature metadata | Wrong normalization, broadening, classification or a lifecycle call during metadata validation |
| Service forwarding | Rewritten inputs, wrong caller token, early completion, forbidden effects or exception replacement |
| Finding validation and SQLite | Swapped fields, lost stable keys, duplicate replay identity, bad query scope or unsafe storage errors |
| Prompt rules and metrics | Changed score boundaries, reordered diagnostics, UTF-16/code-point confusion or shared-state races |
| SDK wire and registration | Private service parameters leaking into schemas, wrong request payload, missing registration or wrong JSON projection |
| Fresh-process composition | Disabled assembly loading, descriptor drift, shared type duplication or incorrect UI actions |
| Cancellation and shutdown | Work detached from cancellation, incomplete cleanup or duplicate disposal |
| Known-commit response loss | Retry creates a new Finding after process restart |

## Execution

```powershell
./scripts/Test-Epic.ps1 -Dotnet ./.tools/dotnet/dotnet.exe
```

- The script publishes fresh production and fixture folders, then runs the full Release solution without a test filter.
- Raw TRX receipts stay under artifacts/verification. Keep their timestamps and bytes unchanged.
- Focused diagnosis may use a filter. Record it as focused evidence and run every affected suite before delivery.
- Public source projects generate XML documentation. Warnings remain errors.
- [Verification](epic-verification.md) records exact commands, suite counts, warnings, hashes and documentation checks.

## Deliberate limits

- No unit test uses network access. The test runner itself needs a local connection to its host process.
- No browser rendering, assistive-technology audit or publication-host Mermaid rendering is established by these suites.
- Cancellation notification and host shutdown are exercised. Automatic cancellation notification from every SDK/client revision is not asserted.
- A known committed response is discarded. An interrupted SQLite commit, MOD102 fault injection, power loss and an external authoritative system are not simulated.
- The native SQLite library is exercised by storage contracts. Native loader failure injection and conflicting native versions are not covered.
- Filesystem links and package provenance checks receive source review and selected package-failure tests. Platform-specific reparse-point and ACL combinations are not exhaustively tested.
- The real fixed-window timer replenishment is not time-driven unit-tested. Budget decisions and lease disposal use a controlled SDK limiter.
- Defensive null collections supplied directly to low-level host APIs are not a supported caller contract. Metadata corruption through trusted module code is not fuzzed.
- No business approval of syntax-only analysis, text heuristics or the simplified Finding aggregate is inferred.

## Sources

- [Canonical requirements](epic-requirements.md)
- [Unit tests](../tests/Epic.UnitTests/Epic.UnitTests.csproj)
- [Adapter and wire contracts](../tests/Epic.ContractTests/Epic.ContractTests.csproj)
- [Process isolation suite](../tests/Epic.Architecture.Tests/Epic.Architecture.Tests.csproj)
- [Verification runner](../scripts/Test-Epic.ps1)
- [Recorded results](epic-verification.md)
