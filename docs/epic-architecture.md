| Field | Value |
|---|---|
| Feature | Epic MCP baseline |
| Document | Architecture |
| Last updated | 2026-11-02 15:32:34 +01:00 |
| Time zone | Europe/Berlin, UTC+01:00 |
| Purpose | Describe current behavior and separate it from the proposed design. |
| Scope | The five C# projects under src. |
| Authority | Local source and recorded checks; no business or deployment sign-off |

# Epic MCP baseline

## Purpose and status

- Run a startup-configured MCP server with three optional business modules.
- The [architecture report](../../ddd-process/epic-base-architecture.md), dated 2026-11-02, is the design source. Its sample code was not an executed implementation receipt.
- This page describes current local implementation. [Requirements](epic-requirements.md) own the expected behavior. [Testing](epic-testing.md) owns the verification boundaries. [Verification](epic-verification.md) owns results and limitations.
- No Git metadata exists in this checkout. Source and binary hashes identify reviewed evidence. They do not establish a branch, commit, merge or deployment.

## Ownership

| Project | Owned responsibility | Application boundary |
|---|---|---|
| Epic.Mcp | Lifecycle, feature and capability contracts, optional evaluator and JSON dispatch ports | [ModuleContracts.cs](../src/Epic.Mcp/ModuleContracts.cs) |
| Epic.Mcp.Host | Selection, catalog validation, isolated loading, readiness, permissions, stdio and optional HTTP shell | [Program.cs](../src/Epic.Mcp.Host/Program.cs) |
| Epic.Analysis | Per-operation Roslyn syntax adapter and bounded process-local analysis results | [AnalysisService.cs](../src/Epic.Analysis/AnalysisService.cs) |
| Epic.Labs.Findings | Finding validation, SQLite registration, replay and retrieval | [Finding.cs](../src/Epic.Labs.Findings/Finding.cs) |
| Epic.PromptAssistance | Instruction selection, baseline rule evaluation, process-local metrics and efficiency panel | [PromptService.cs](../src/Epic.PromptAssistance/PromptService.cs) |

Which component depends on which? Solid arrows are current project references. Dotted arrows are conditional startup loading, not project references.

```mermaid
flowchart TD
    HOST["Epic.Mcp.Host"] --> CONTRACTS{{"Epic.Mcp"}}
    ANALYSIS["Epic.Analysis"] --> CONTRACTS
    FINDINGS["Epic.Labs.Findings"] --> CONTRACTS
    PROMPT["Epic.PromptAssistance"] --> CONTRACTS
    HOST -. selected at startup .-> ANALYSIS
    HOST -. selected at startup .-> FINDINGS
    HOST -. selected at startup .-> PROMPT
```

- Business projects have no references to each other. The host has no static reference to their implementations.
- Finding is the durable aggregate. Analysis results remain observations. Analysis never registers a Finding automatically.
- Shared business DTOs exist only for the host-required prompt evaluation port. Other request and result types stay in their modules.
- The current CapabilityRegistry constructor takes module metadata, not LoadedModule handles. This changes its direct host API constructor contract. No compatibility adapter is supplied.

## Startup mechanism

How does a selected composition become ready? Every failure shown aborts startup before serving. Registration or provider-build failure also aborts at the build step.

```mermaid
flowchart TD
    PARSE["Parse selected IDs"] --> VALIDATE["Validate selected manifests and hashes"]
    VALIDATE --> LOAD["Load selected contexts and entry types"]
    LOAD --> FEATURES["Validate primitive and capability descriptors"]
    FEATURES --> BUILD["Register services and primitives, build provider"]
    BUILD --> INITIALIZE["Initialize modules in dependency order"]
    INITIALIZE --> READY["Mark ready, start transports"]
    PARSE --> FAIL["Exit with MOD classification"]
    VALIDATE --> FAIL
    LOAD --> FAIL
    FEATURES --> FAIL
    BUILD --> FAIL
    INITIALIZE --> FAIL
```

- The catalog reads selected packages only. A broken unselected package is not validated or loaded.
- Each selected module uses a non-collectible AssemblyLoadContext and AssemblyDependencyResolver.
- Four boundary assemblies share Default identity: Epic.Mcp, ModelContextProtocol, ModelContextProtocol.Core and Microsoft.Extensions.DependencyInjection.Abstractions.
- Package SHA256 inventories detect changed or missing bytes. They do not authenticate a replaced manifest. Modules remain trusted first-party code with process privileges.
- Scope and provider-build validation precede initialization. Successful initialization precedes both transports.
- Shutdown uses Host cancellation and DI disposal. A normal shutdown record is not proof of service disposal; fixture disposal evidence checks that separately.
- Structured logs use stderr. Stdout belongs to MCP framing.

## Configuration and deployment

| Input | Current contract |
|---|---|
| global.json | Exact SDK pin; no roll-forward |
| Directory.Build.props | net11.0, C# 14.0, deterministic builds, warnings as errors, no trimming, single-file or AOT |
| MCP SDK package references | Exact version 2.3.0 |
| MCP_MODULES | Missing or blank selects core; lowercase catalog IDs select modules |
| MCP_MODULE_ROOT | Deployment-controlled root; defaults to modules beside the host |
| MCP_ALLOWED_ACTIONS | Missing permits selected actions; empty permits none; otherwise ordinal comma-separated permissions |
| MCP_FINDINGS_DATABASE | SQLite file; defaults to data/findings.db beside the host |
| MCP_UI_URL | Optional explicit loopback HTTP URL |
| MCP_UI_TOKEN | Required for HTTP data and actions; at least 32 UTF-16 units |
| MCP_TEST_DIAGNOSTICS | Exact value 1 enables authenticated test routes |
| MCP_TEST_SHUTDOWN_FILE | Test-only shutdown receipt destination |

- Publish through [Publish-Epic.ps1](../scripts/Publish-Epic.ps1). Use an empty destination inside this checkout.
- The default is a framework-dependent, untrimmed folder. Self-contained publication requires an explicit runtime.
- The shell and bootstrap script are public on loopback. Other HTTP routes require the bearer token. Every MCP façade and module action also checks its capability permission.
- The HTTP request budget and authorized business-operation budget each allow 500 per second per process. MCP calls and UI actions share the operation budget.
- MCP uses stdio. HTTP is the optional shell and action API, not an HTTP MCP transport.

```powershell
./scripts/Publish-Epic.ps1 -Output artifacts/manual-publish
$env:MCP_MODULES = 'analysis,findings,prompt-assistance'
dotnet ./artifacts/manual-publish/Epic.Mcp.Host.dll
```

- The example requires the pinned SDK/runtime on PATH and an empty output directory. The workspace-local executable can be passed through the script's Dotnet parameter.
- No remote publication, package signing service or production identity federation is implemented.

## Observable primitives

| Module | Tools | Resource URI | Prompt |
|---|---|---|---|
| Analysis | analysis_analyze_code, analysis_get_result | analysis://results/recent | None |
| Findings | findings_register, findings_get, findings_query | findings://recent | None |
| Prompt Assistance | prompt_select_instruction, prompt_evaluate, prompt_efficiency_metrics | prompt://metrics | prompt_improve |

- Primitive names and input schemas belong to each module. Declarations are checked against actual SDK discovery.
- An unsupported primitive family has no list handler. Method-not-found is not an empty successful list response.
- The API comments are the caller-contract home for parameter units, ranges, nullability and recovery.
- Analysis performs syntax parsing, not semantic or security analysis.
- PromptService.SelectInstruction selects one of two fixed lines using a case-insensitive test substring. PromptTools exposes it as prompt_select_instruction.
- Prompt scores measure three deterministic text rules. They are not model judgments or measured token savings.
- No view-selector component is implemented. The design report contains no view-selector requirement; the shell displays initialized capabilities.
- SQLite stores the operation key and Finding together. After response loss, replay the same key and content. An uncertain commit is MOD102, and must not cause a new-key retry.
- The HTTP panel is ordinary host HTML plus the selected prompt module's script. MCP Apps is not used.
- Timing, native fault injection, interrupted SQLite commit and publication-host rendering limits are recorded in [Verification](epic-verification.md).

## Sources

- [Design report, dated 2026-11-02](../../ddd-process/epic-base-architecture.md)
- [Canonical requirements](epic-requirements.md)
- [Test boundaries and intent](epic-testing.md)
- [Verification evidence](epic-verification.md)
- [Module catalog](../src/Epic.Mcp.Host/ModuleCatalog.cs)
- [Module loader](../src/Epic.Mcp.Host/ModuleLoadContext.cs)
- [UI endpoints](../src/Epic.Mcp.Host/UiEndpoints.cs)
- [SQLite adapter](../src/Epic.Labs.Findings/SqliteFindingRepository.cs)
