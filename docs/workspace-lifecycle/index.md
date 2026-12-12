# Index deletion design

Index owns catalogs, uploaded bytes, summary requests, and dossier graphs through workspace-scoped index keys. The [shared design](README.md) defines the fence and purge transaction.

## Ownership and purge

- Add a deployment foreign key from `Indexes.WorkspaceId` to Workspace. Keep complete composite workspace, index, and child keys. Validate a dossier source against both its revision's dossier and the attached document so a document across an owner boundary cannot affect the purge.
- Count scoped rows and sum document sizes from metadata as needed. Upload already stores payload and metadata together. The database revision covers both, including a summary that changes metadata only. Delete payloads by scoped key without loading document bodies during preview or confirmation.
- Remove dossier source and page links, composition revisions, recording and statement revisions, recordings, and dossiers in dependency order. Remove summary and upload receipts and payload rows before documents. Remove folders before index roots and keep the existing parent and replay rules.

## Summary and upload writes

- At reservation or completion, resolve the summary request to its owning workspace, index, and document inside the writer transaction. Verify authorization and that the reservation still matches its source and current document. Apply metadata and settle the receipt together. A removed or superseded request returns the existing unavailable outcome.
- Recheck full keys on upload and dossier replay through their existing stores. Preserve exact replay while the scope is eligible. A verified precommit restore permits the same operation if the original reservation or receipt and inputs still match. If any of those have changed, require a fresh request.

## Acceptance

- Seed overlapping index keys, dossier and document identities across workspaces. Verify the target graph and payloads are gone and the neighboring workspace retains its bytes and reads.
- Race summary completion with deletion, restore, and a changed document. Verify current eligibility and expected inputs control settlement. Confirm a metadata write invalidates an issued preview and a no-write replay leaves it valid.
- Observe preview and confirmation on a populated database and assert zero payload reads. Run the populated purge with foreign keys enabled.

## Sources

- [Index root mapping](../../src/Epic.Index.Data.Sql/Configurations/IndexConfiguration.cs) and [dossier source mapping](../../src/Epic.Index.Data.Sql/Configurations/DossierSourceConfiguration.cs)
- [Document storage](../../src/Epic.Index.Data.Sql/SqliteIndexDocumentStore.cs) and [summary storage](../../src/Epic.Index.Data.Sql/SqliteIndexSummaryStore.cs)
- [Index storage contracts](../../tests/Epic.ContractTests/IndexStorageContractTests.cs)
