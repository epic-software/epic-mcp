# Index SQL transaction boundaries

Write services own their transactions. Keep a dossier update and any source rows, folder or document metadata, and retained receipt it creates in the same transaction. A failed or stale write must not leave a partial dossier revision. An exact replay can return the retained result without adding another revision.

When a read combines multiple queries for a dossier, keep them within one deferred read transaction so the caller sees a single snapshot. See [Index storage contract tests](../../tests/Epic.ContractTests/IndexStorageContractTests.cs).
