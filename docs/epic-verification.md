| Field | Value |
|---|---|
| Feature | Epic MCP baseline |
| Document | Verification record |
| Last updated | 2026-11-02 15:32:34 +01:00 |
| Time zone | Europe/Berlin, UTC+01:00 |
| Purpose | Record inspected source, executed checks and remaining uncertainty |
| Scope | C# baseline documentation and all three affected C# suites |
| Authority | Automated local verification and local diagram inspection; no business or deployment sign-off |

# Epic baseline verification

## Intended revision

- Workspace: C:/Repositories/ddd-poc, current checkout.
- No Git metadata exists here. No branch, commit, merge or remote publication is asserted.
- The [source manifest](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/source-manifest.json) records source, configuration, fixtures and scripts before publication and tests. The runner confirmed identical hashes afterward.
- Manifest SHA256: FA0E787FEF8EE9CDF373F60B78DED98FA8994F4F643149AB5E326E4922A6B967.
- [Execution context](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/verification-context.json) records SDK 11.0.100-rc.3.26522.148, Release, no filter and exit code 0.
- Current behavior belongs in [Architecture](epic-architecture.md). Expected behavior belongs in [Requirements](epic-requirements.md). Coverage limits belong in [Testing](epic-testing.md#deliberate-limits).

## Executed result

- Executed on 2026-11-02 from 15:22:20 through 15:24:32, Europe/Berlin, UTC+01:00.
- Ran Test-Epic.ps1 with the workspace-local dotnet executable. It published fresh host, production modules and failure fixtures before the complete solution test command.
- Command: dotnet test Epic.slnx -c Release --disable-build-servers -m:1 -p:UseSharedCompilation=false --logger trx --results-directory &lt;run&gt;/results.
- Filter: none. No test was skipped. The table contains disjoint suites from one final run, not accumulated passes from repeated runs.

| Suite | Passed cases | Failed | Raw receipt |
|---|---|---|---|
| Epic.UnitTests | 66 | 0 | [TRX](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/results/eric_LAPTOP-5JA7MJF1_2026-11-02_15_24_32_net11.0.trx) |
| Epic.ContractTests | 26 | 0 | [TRX](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/results/eric_LAPTOP-5JA7MJF1_2026-11-02_15_24_30_net11.0.trx) |
| Epic.Architecture.Tests | 78 | 0 | [TRX](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/results/eric_LAPTOP-5JA7MJF1_2026-11-02_15_22_21_net11.0.trx) |
| Total | 170 | 0 | [Enriched cases](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/enriched-test-results.json) |

- The compiled metadata audit found 77 test methods and mapped every method to one of 24 canonical requirement anchors. The [inventory](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/compiled-test-inventory.md) lists every changed test method; [JSON](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/compiled-test-inventory.json) also records assembly hashes.
- C# compilation completed without warnings or errors. NETSDK1057 appeared as SDK preview information.
- XML documentation generation is enabled for all five production projects. Missing public XML documentation remains a build error under warnings-as-errors.
- The TypeScript application suites were not rerun for this documentation and C# test change. Their previous results are not counted here.

## Review findings and disposition

| Verified observation | Consequence | Disposition and evidence |
|---|---|---|
| The selector success fixture used evaluator-shaped input for prompt_select_instruction | An absent-primitive rejection could be mistaken for a schema-valid request check | Fixtures now identify the exact destination. Selected production registrations validate each success fixture in McpWireTests. |
| Earlier service checks combined several operations and outcomes | A failure did not identify the broken boundary | Pure service tests use owned interfaces; wire and process checks have separate subjects and requirement traits. |
| The rate-budget test depended on a live one-second timer | Replenishment could change the expected outcome | An internal constructor supplies a controlled SDK limiter. Permission checks, one-permit acquisition and lease disposal are pinned directly. |
| CapabilityRegistry required loader handles although it reads module metadata | Pure pipeline tests needed unrelated loader state | The constructor now accepts IMcpModule metadata. This is a direct host API constructor change; no compatibility adapter was added. |
| SQLite failure translation discarded the original exception | Local diagnosis lost the underlying failure | MOD101/MOD102 retain InnerException while caller messages remain safe. The contract suite checks classification and retained SQLite context. |
| The local Epic guide was absent at review start | README pointed to an unavailable description | The four scoped Epic pages now separate requirements, implementation, tests and results. The reason for the earlier removal is unknown. |

- SOLID review: analysis and persistence depend on owned ports; the host optional evaluator depends on its shared port; registry queries no longer depend on loader handles.
- DRY review: requirements own invariant descriptions, API XML owns caller details, testing owns boundary and coverage policy, this page owns execution receipts. README links to those homes.
- YAGNI review: no business module dependencies, hot reload, untrusted extension framework, migration layer or view selector were introduced.
- Diagnostic review: startup MOD classifications stay unchanged. Application forwarding preserves exception identity. Storage translation keeps its safe external classification and now retains the original inner failure.

## Documentation validation

| Check | Performed evidence | Limit |
|---|---|---|
| Source review | Project references, signatures, failure branches, environment inputs and the report were inspected | A source review does not execute a branch |
| API documentation | Five generated XML files compile with missing-public-documentation diagnostics enabled | Compiler checks do not prove every sentence |
| Requirement ownership | Compiled method traits and all 24 local requirement anchors were matched | Does not establish business acceptance |
| Links and examples | Local Epic links, anchors, inventory links, script examples and argument names checked; see the validation receipt | Existing UI links outside the changed Epic section were not reconciled |
| Mermaid source and render | Two blocks parsed and rendered by Mermaid 11.17.2 in local Chrome 156.0.8078.76 | A bare Node parse first failed because no browser DOM was present |
| Local visual inspection | Both PNG previews inspected at an 800 CSS-pixel viewport with 768-pixel content width; no observed clipping; fitted labels measured 16 and 14.52 CSS pixels | No publication-host or application UI rendering acceptance |
| Line endings | 73 authored source, test, script and documentation files checked for CRLF | Raw receipts and third-party/generated files were preserved |

- Diagram sources and screenshots: [dependencies](../artifacts/documentation-review/diagram-1.mmd), [dependency preview](../artifacts/documentation-review/diagram-1.png), [startup](../artifacts/documentation-review/diagram-2.mmd), [startup preview](../artifacts/documentation-review/diagram-2.png).
- The browser invocation parsed and rendered the actual Mermaid source. No structural-preview result is presented as host rendering.
- No browser or assistive-technology acceptance of the MCP shell is claimed.
- A shutdown record proves the normal host path reached its receipt. Separate service evidence proves disposal. The stopped client's exception subtype is not a promised shutdown contract.

## Historical evidence

- The [earlier 43-case receipt](../artifacts/verification/548341b7308147c481b8276a43748ed7/results/eric_LAPTOP-5JA7MJF1_2026-11-02_13_00_07_net11.0.trx) records execution from 13:00:00 through 13:01:22 on 2026-11-02, UTC+01:00.
- Its SHA256 remains EDF62B04AE95B97E13D31DCAF98B1A5BFF3AB220CA56D75D4EC8296EEC0D146E. Its date and bytes were not rewritten, and reformatting this page did not rerun those checks.
- Intermediate runs remain under artifacts/verification. One complete-solution attempt stopped at a contract-test compile error; a later focused contract run exposed the invalid selector fixture. Neither is treated as the final accepted result.

## Sources

- [Architecture report, dated 2026-11-02](../../ddd-process/epic-base-architecture.md)
- [Canonical requirements](epic-requirements.md)
- [Current implementation](epic-architecture.md)
- [Test intent and limits](epic-testing.md)
- [Documentation validation receipt](../artifacts/documentation-review/validation.json)
- [Final execution context](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/verification-context.json)
- [Final source manifest](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/source-manifest.json)
- [Compiled test inventory](../artifacts/verification/0c29033d51da4e88b40295c6ef420cf9/compiled-test-inventory.md)
