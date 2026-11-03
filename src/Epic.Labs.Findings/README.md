# Findings persistence

`findings_register` requires `operationKey`, `ownerReference`, `repositoryKey`, `revisionId`, `evidenceSchemaVersion`, `title`, `shortDescription`, `severity` and `reportBase64`. The operation key, identities and authored text retain their exact values. The report may be empty. A nonempty report must decode to valid UTF-8 with CRLF line endings. `optionalEvidence` is structured. `blockMetadata` is an optional string because the domain retains opaque text. The former three-field request is a breaking contract.

`findings_get` adds a `detail` member to the summary. It contains both revisions, base64 report bytes, origin and ordered Remark IDs. `findings_query` and `findings_recent` return summaries. They search the current title and short description using SQLite's ASCII case folding and return at most 100 matches, newest creation instant first and identity ascending for ties.

## Database

- `MCP_FINDINGS_DATABASE` selects a file. Relative paths resolve from the host's base directory. The default is `data/findings.db`.
- A legacy database requires a new path or an explicit data migration. Startup stops before readiness when it finds the old schema.
- Set `MCP_FINDINGS_SEED_DEMO=true` to opt in to one deterministic demo Finding. Startup applies migrations before seeding.
- Use a local disk because SQLite WAL requires processes on the same host. If an interrupted migration leaves `__EFMigrationsLock` behind, verify no process is migrating before clearing the stale lock.
- Replay the same validated payload with the exact operation key after response loss or a `MOD102` uncertain commit. A changed payload under that key fails. A new operation may reuse a revision identity only for identical evidence.

The solution pins .NET 11 RC3. Run `dotnet tool restore` from the repository root before generating or reviewing migrations.

```powershell
dotnet ef migrations script 0 InitialFindings --project src/Epic.Labs.Findings --startup-project src/Epic.Labs.Findings
./scripts/Test-Epic.ps1
```

## Requirements and verification

Test traits identify the requirements below. The published suite uses the real module load context and bundled native SQLite.

| Requirement | Behavior | Verification |
|---|---|---|
| `finding-forwarding` | Admit the domain facts before storage. Preserve the caller token, pending completion, repository result and failure. | `Epic.UnitTests.FindingTests` |
| `finding-storage` | Replay after reopening, reject a changed payload, map detail fields, search current text, reconcile repeated operations and classify an inaccessible store. | `Epic.ContractTests.AdapterTests` |
| `finding-revision-integrity` | Reject reuse of a scoped revision identity with changed evidence. Preserve the original bytes and digest. | `FindingsPersistenceTests.RegisterAsync_ReusedArtifactIdentity_RejectsChangesAndKeepsOriginalBytes` |
| `finding-evidence-roundtrip` | Preserve exact report bytes, text metadata, digest, evidence order and absent versus empty inventories. | `FindingsPersistenceTests.GetAsync_PreservesOrderedEvidenceAndAbsentVersusEmpty` |
| `finding-revision-transition` | Keep the initial artifact after a revision. An exact replay leaves the update time unchanged. Reject stale versions. | Both tests with the trait in `FindingsPersistenceTests` |
| `finding-storage-constraints` | Every runtime connection enables composite foreign keys. Reject cross-repository pointers. | `FindingsPersistenceTests.SaveChangesAsync_ForeignKeysRejectCrossRepositoryPointers` |
| `finding-detail-integrity` | Persist and rehydrate the accepted Finding aggregate, both revisions, nested verification evidence, original offsets and ordered links. Reject corrupt persisted evidence. | `FindingsPersistenceTests.GetAsync_RoundTripsAcceptedDomainFindingAndRejectsCorruptEvidence` |
| `finding-write-recovery` | Precommit cancellation and bounded writer contention leave no partial registration. A failure at commit reports uncertainty and allows replay. | Both tests with the trait in `FindingsPersistenceTests` |
| `finding-query-bound` | Return at most 100 matches in UTC instant and identity order. Retain original offsets. | `FindingsPersistenceTests.QueryAsync_CapsResultsAndOrdersByInstantThenIdentity` |
| `finding-recovery`, `finding-process-replay` | Reconcile a discarded response after restart and converge when two published hosts share one operation. | The replay tests in `Epic.Architecture.Tests.RecoveryTests` |
| `finding-demo-seed`, `finding-startup` | Seed only with opt-in, exactly once across restarts. Migration failure prevents readiness. | The initialization tests in `Epic.Architecture.Tests.RecoveryTests` |
| `http-input`, `mcp-wire` | Reject the legacy request, accept explicit registration facts and expose summary and detail at the wire boundary. | `BehaviorTests.PostAction_DeliberatelyInvalidInput_ReturnsBadRequest`, `BehaviorTests.PostAction_ValidInput_UsesSelectedModuleSchema`, `McpWireTests.CallToolAsync_ReadPrimitive_ProjectsArrangedApplicationState` |
| `finding-legacy-database` | Reject the old schema with a recovery path and preserve the original rows. | `FindingsPersistenceTests.InitializeAsync_LegacySchemaFailsWithRecoveryPathAndLeavesDataIntact` |
| `project-boundaries` | The Findings module owns its domain dependency. The domain has zero project or package dependencies. | `PackageTests.ReadProject_ProductionProject_HasOnlyExpectedProjectDependencies` |
| `finding-registration-wire` | The MCP tool rejects the three-field request and operation key reuse with changed attribution. The successful registration is the only row. | `McpWireTests.CallToolAsync_RegistrationRejectsLegacyAndConflictingRequests` |
| `composition-discovery` | Published-host discovery waits for startup migrations within the test startup deadline. | `CompositionTests.Discover_SelectedComposition_AdvertisesExactPrimitiveInventory` |

## Sources

- [Epic Findings persistence blueprint](../../../ddd-process/epic-ef-arch.md)
- [Epic review domain](../Epic.Domain/README.md)
