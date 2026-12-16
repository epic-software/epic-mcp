# Designer deletion design

Designer owns the workspace model and the evidence linked to it. Git repositories, provider connections, and remote work items have separate lifetimes. [Shared design](README.md)

## Ownership and purge

- Keep deployment ownership mappings on Designer roots. Follow full workspace and domain keys through definitions, processes, scenario receipts, and requirement links. Use the declared owner relationships to scope each delete.
- Remove work-item associations and step-requirement dependents first. Delete code locations and baseline rows before implementation updates, and updates before their sources and step-requirement links. Remove steps before flows and flows from leaves to roots with foreign keys enabled. Remove concept relationships and fields before concepts and domains.
- Keep graph order in Designer's SQL adapter. The shared transaction rolls back the full purge if Designer finds an inconsistent graph or a restrictive edge blocks removal.

## Deferred results

- Keep Git and work-item lookups outside SQLite. Recheck the actual workspace, provider membership, linked source or work item, and relevant aggregate version or pinned baseline under the writer lock before storing a result.
- Keep the existing flow structure version and scenario replay rules. Closure is enforced by the database fence. A workspace restored before commit can accept a result whose current scope and prerequisites still match. A deleted owner or replaced input returns the existing unavailable or conflict outcome.

## Acceptance

- Use two workspaces with overlapping local IDs. Seed nested flows, scenario receipts, step-requirement links, evidence history, and work-item references. Prove complete target removal and preservation of the other graph.
- Pause hosted source and work-item results across purge and verified restoration. Expect rejection after deletion and revalidation after restoration. Verify ordinary version conflicts still surface for changes in an active workspace.

## Sources

- [Designer ownership mappings](../../src/Epic.Designer.Data.Sql/DesignerDataModel.cs) and [flow hierarchy mapping](../../src/Epic.Designer.Data.Sql/Configurations/FlowConfiguration.cs)
- [Source workflow](../../src/Epic.Designer/Sources/DesignerSources.cs), [evidence workflow](../../src/Epic.Designer/Evidence/DesignerEvidence.cs), and [work-item workflow](../../src/Epic.Designer/WorkItems/DesignerWorkItems.cs)
- [Designer business acceptance](../../tests/Epic.ContractTests/Requirements/designer-business-acceptance.json)
