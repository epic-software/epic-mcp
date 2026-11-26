# Workspace SQLite transaction boundaries

Registration and binding writes open and complete their own transactions. Keep workspace registration, its repositories, and the replay identity together so a failure cannot leave partial registration. A chat binding and its initial project default are written together; replacing the chat binding must not clobber an existing project default.

The shared SQLite connection policy pools writable connections. Workspace snapshot reads remain read-only and unpooled so a retained read-only handle cannot prevent WAL cleanup during a quiescent file handoff. For database copy or recovery, stop clients and use the packaged maintenance tool rather than assuming disposal of an adapter closes every pooled connection. See [Workspace storage contract tests](../../tests/Epic.ContractTests/WorkspaceStorageContractTests.cs) and [update guarantees and recovery](../../scripts/README.md#update-guarantees-and-recovery).
