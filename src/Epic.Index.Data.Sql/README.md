# Index SQL transaction boundaries

The unit of work owns the transaction; the application decides what a write changes. `SqliteIndexUnitOfWork` runs one write in one transaction, so a dossier update and any source rows, folder or document metadata, and retained receipt it stages commit together. A failed or stale write must not leave a partial dossier revision. An exact replay can return the retained result without adding another revision.

A read runs in one deferred read transaction, so the caller sees a single snapshot. The tables of the indexes come from [`Epic.Index.Data.EntityFramework`](../Epic.Index.Data.EntityFramework); this project adds what is SQLite. See [Index storage contract tests](../../tests/Epic.ContractTests/IndexStorageContractTests.cs).
