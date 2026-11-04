# Epic Architecture and Development Guide

**Report date: November 4, 2026 — Europe/Amsterdam**

This report separates four evidence classes: **Verified external** means confirmed against current primary documentation; **Supplied Epic baseline** means stated in the brief but not independently verified because no Epic checkout was mounted in the research environment; **Runnable but untested** means code is designed against documented EF Core 10 APIs but was not compiled against Epic; **Proposed** means an architectural recommendation rather than existing Epic behavior.

## Baseline, EF Core version, and SQLite operating model

### Repository baseline

**Repository verification status: unavailable.** I searched the available filesystem for `global.json`, `Directory.Build.props`, `Epic.slnx`, `EpicDbContext`, `EpicDbContextFactory`, `PullRequestConfiguration`, migration snapshots, and similarly named files and found no Epic checkout. Consequently I cannot truthfully classify any repository detail as independently verified.

The following should therefore be treated as **Supplied Epic baseline**, not repository verification: Epic currently targets a .NET 11 release candidate with EF Core 11 RC packages; Findings, Workspace, and Index share SQLite; `Epic.Infra.Sql` owns the active schema and persistence; `Epic.Infra.Sql.Legacy` owns legacy import behavior; Markdown bodies live on disk while Index metadata lives in SQLite; and the Pull Request mapping contains an index combining nested repository identity members with a persisted reference. That final mapping is material because EF Core 11 added support for indexes containing scalar members nested inside complex types, whereas EF Core 10 does not provide that syntax. citeturn506773search27turn506773search39

### Recommended version path

As of November 4, 2026, the current supported .NET 10 release is **10.0.14**, with **SDK 10.0.403**. .NET 10 is LTS and is supported through November 14, 2028. Microsoft recommends using the highest available patch of a supported EF Core release; the matching Microsoft EF packages and `dotnet-ef` tool are **10.0.14**. citeturn349407search0turn349407search2turn349407search4turn506773search0turn506773search4

The current .NET 11 release is **11.0.0-rc.3 / SDK 11.0.100-rc.3.26522.148**, released October 25, 2026. It is a supported “go-live” prerelease, but RC3 support ends November 10, 2026; EF Core `11.0.0-rc.3.26522.148` is likewise prerelease and targets `net11.0`. citeturn396000search0turn396000search1turn396000search4

My recommendation is therefore independent of the database-provider decision:

| Path | Status on Nov. 4, 2026 | Epic consequence | Recommendation |
|---|---|---|---|
| **`net10.0` + EF Core 10.0.14** | GA, LTS | Requires remapping the known Pull Request complex-member index; otherwise gives the most conservative support baseline | **Recommended now** citeturn349407search0turn506773search27 |
| **`net11.0` app + EF Core 10.0.14** | Technically compatible through normal .NET/NuGet framework compatibility, but EF10 itself targets .NET 10 | Lets application code stay on newer runtime while persistence stays EF10; creates an unnecessary mixed-version support story | Acceptable transition, not preferred citeturn506773search6turn506773search20turn349407search4 |
| **`net11.0` + EF Core 11 RC3** | Go-live prerelease, shortly before GA | Retains the supplied complex-property-index mapping and other EF11 behavior | Keep only when Epic deliberately accepts prerelease churn; otherwise move to LTS now citeturn396000search1turn506773search27turn506773search39 |

The concrete EF11 feature Epic is known to rely on is **indexes over nested complex-type properties**. EF Core documentation explicitly says that this capability starts with EF11. A move to EF10 therefore does **not** imply a database schema change, but it does require expressing the same physical indexed columns using a different EF model. citeturn506773search27

I would centralize versions approximately as follows:

```xml
<!-- Directory.Build.props or Directory.Packages.props -->
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework>
</PropertyGroup>

<ItemGroup>
  <PackageVersion Include="Microsoft.EntityFrameworkCore"
                  Version="10.0.14" />
  <PackageVersion Include="Microsoft.EntityFrameworkCore.Sqlite"
                  Version="10.0.14" />
  <PackageVersion Include="Microsoft.EntityFrameworkCore.Design"
                  Version="10.0.14" />
</ItemGroup>
```

```json
// global.json
{
  "sdk": {
    "version": "10.0.403",
    "rollForward": "latestPatch"
  }
}
```

```bash
dotnet new tool-manifest
dotnet tool install dotnet-ef --version 10.0.14
```

These versions correspond to the current .NET 10 SDK, Microsoft SQLite provider, Design package, EF runtime, and CLI tool. citeturn349407search2turn349407search3turn506773search0turn506773search4turn506773search7

### Runtime registration and context lifetime

`DbContext` represents a unit of work; `AddDbContext` registers it as **scoped by default**, and EF explicitly disallows concurrent operations on one context instance. For an MCP server or background processing model where a logical operation may not align with a web-request scope, `AddDbContextFactory` is preferable: create one context per command/query/job and dispose it after the unit of work. citeturn554850search0

```csharp
services.AddDbContextFactory<EpicDbContext>(options =>
{
    options.UseSqlite(connectionString);
});
```

A design-time factory is useful when migrations live in infrastructure and startup configuration is elsewhere. If `IDesignTimeDbContextFactory<EpicDbContext>` exists, EF tools use it instead of the other discovery mechanisms. citeturn554850search1

```csharp
public sealed class EpicDbContextFactory
    : IDesignTimeDbContextFactory<EpicDbContext>
{
    public EpicDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("EPIC_MIGRATION_DB")
                 ?? "Data Source=epic-design.db";

        var options = new DbContextOptionsBuilder<EpicDbContext>()
            .UseSqlite(cs)
            .Options;

        return new EpicDbContext(options);
    }
}
```

Migration commands should be repository-local and deterministic:

```bash
dotnet tool restore

dotnet ef migrations has-pending-model-changes \
  --project src/Epic.Infra.Sql \
  --startup-project src/<startup-project>

dotnet ef migrations add <MigrationName> \
  --project src/Epic.Infra.Sql \
  --startup-project src/<startup-project>

dotnet ef database update \
  --project src/Epic.Infra.Sql \
  --startup-project src/<startup-project>
```

`has-pending-model-changes` has existed since EF8 and is specifically intended for detecting an EF model that differs from the migration snapshot. EF migrations compare the current model with that snapshot when scaffolding a migration. citeturn554850search2turn554850search3

### SQLite operating rules

Enable foreign-key enforcement explicitly in the connection string unless Epic intentionally depends on the native SQLite build default:

```text
Data Source=epic.db;Foreign Keys=True;Default Timeout=30
```

Microsoft.Data.Sqlite documents that `Foreign Keys=True` runs `PRAGMA foreign_keys = 1` after opening the connection; SQLite itself states that FK enforcement is otherwise connection-specific and historically defaults off. citeturn554850search6turn554850search9

For Epic's shared Findings/Workspace/Index file, use **WAL** unless a deployment constraint prevents it. WAL permits readers and one writer to proceed concurrently, but SQLite still permits only **one writer at a time**, so WAL improves read/write overlap without turning SQLite into a multi-writer database. WAL also requires the processes accessing a database to be on the same host rather than a network filesystem. citeturn554850search8

```sql
PRAGMA journal_mode = WAL;
PRAGMA foreign_keys = ON;
```

Microsoft.Data.Sqlite automatically retries busy/locked operations up to the command timeout. That makes short transactional writes appropriate; long-running write transactions should be treated as a design smell because they monopolize SQLite's single writer. citeturn554850search5turn554850search8

Use `SqliteConnection.BackupDatabase()` for application-aware online backup rather than blindly copying a live WAL database file. Microsoft documents that the API can back up an open database, although its current implementation blocks writers while copying. citeturn554850search7

I would provision and migrate the database **before MCP begins serving requests** when any migration is pending. EF's SQLite migration locking uses a `__EFMigrationsLock` table; a process crash can leave an abandoned lock. Applying schema changes during normal MCP request handling therefore unnecessarily couples startup availability to migration state. citeturn886019search0turn886019search5

### Proving a mapping refactor is schema-neutral

For the Pull Request EF10 compatibility rewrite, require all three checks.

First, before editing the mapping, capture the current snapshot and create a populated database copy. After the mapping change, run:

```bash
dotnet ef migrations has-pending-model-changes
```

It must return no pending changes. Then scaffold a temporary migration:

```bash
dotnet ef migrations add VerifyEf10Mapping \
  --project src/Epic.Infra.Sql \
  --startup-project src/<startup>
```

`Up()` and `Down()` must contain **zero migration operations**; then remove it. Migrations are generated by comparing the current model with the previous model snapshot, so an empty migration is direct evidence that EF sees no schema delta. citeturn554850search2turn554850search3

Second, create a **fresh empty database from the full migration chain** and run persistence tests against it. Third, copy a representative populated Epic database, run the same migrations against the copy, open it through the new model, read existing Pull Requests, insert/update one, and verify uniqueness violations behave identically. SQLite migration operations frequently require table rebuilds, so a model-only unit test cannot prove database compatibility. citeturn886019search0

Tests requiring a real SQLite database include FK enforcement, unique/composite indexes, actual migration SQL and table rebuilds, transaction/concurrency behavior, collation/string semantics, raw SQL, FTS5, WAL/busy handling, and any virtual-table extension. Microsoft explicitly warns that database providers differ in query translation and semantics and recommends real-production-provider coverage. citeturn886019search2

## Domain boundaries and where Epic business rules belong

DDD's practical rule is simpler than its vocabulary: **put the rule with the state that must remain consistent in the same transaction**. An aggregate is that transaction boundary, and its root is the entry point through which state-changing invariants are enforced. Application handlers coordinate the use case; infrastructure persists it. citeturn680717search0turn680717search1turn680717search4

### Accepting a Flag

**Proposed model because the checkout is unavailable.** Treat a `Flag` as an aggregate if accepting it changes Flag-owned status/history atomically.

A plausible invariant is:

> A Flag may be accepted only once, and acceptance records who accepted the exact observation the reviewer saw.

That rule belongs in `Flag.Accept(...)`, not in an application handler or EF configuration, because it determines whether a state transition is valid. Microsoft’s DDD guidance places transition rules and invariants in domain entities/aggregate roots rather than application services. citeturn680717search0turn680717search4

```csharp
public void Accept(ReviewerId reviewer, Instant acceptedAt)
{
    if (Status != FlagStatus.Open)
        throw new DomainRuleViolation("Only an open flag can be accepted.");

    Status = FlagStatus.Accepted;
    AcceptedBy = reviewer;
    AcceptedAt = acceptedAt;

    AddDomainEvent(new FlagAccepted(Id, reviewer, acceptedAt));
}
```

The application handler owns authorization, loading, idempotency, and transaction orchestration:

```csharp
var flag = await repository.Get(command.FlagId, ct);

var reviewer = await authorization.RequireReviewer(command.Actor, ct);

flag.Accept(reviewer.Id, clock.UtcNow);

await db.SaveChangesAsync(ct);
```

The handler supplies facts such as the authenticated reviewer and current time; it does not reproduce the transition rule. This is consistent with Microsoft's guidance that application services coordinate repositories, transactions and external concerns while domain rules remain in the model. citeturn680717search10turn814209search20

### Revising a Finding without losing initial evidence

**Proposed rule:** a `Finding` should preserve the evidence that justified its original creation even when the current description, severity, or later verification evidence changes.

That naturally makes the Finding aggregate contain immutable evidence references or revisions whose identity is controlled through the root:

```text
Finding
 ├─ CurrentTitle
 ├─ CurrentAssessment
 ├─ InitialEvidence[]     <- never replaced
 └─ Revisions[]           <- append-only history
```

The invariant is not “the database row is immutable”; it is “the initial evidence set survives every valid revision.” The aggregate root should enforce this by exposing `Revise(...)` rather than public setters. Aggregate roots exist specifically to keep related entities consistent through one transaction. citeturn680717search0turn680717search6

The transaction is: load Finding with the state needed to enforce the rule → call `Revise` → append revision/evidence changes → commit once. A search index update or regenerated Markdown is a post-commit side effect; it should not determine whether the domain revision itself is valid. Domain-event handlers belong outside the domain model and can trigger application/infrastructure work after state changes. citeturn680717search5turn814209search4

### Refreshing an observed Pull Request

A Pull Request observation is different because the authoritative current title, source branch, provider status or commit SHA may come from GitHub/GitLab rather than from Epic.

The application handler should obtain the external observation first:

```text
provider API
   ↓
ObservedPullRequest facts
   ↓
PullRequest.Refresh(observation)
   ↓
SaveChanges
```

The aggregate owns rules such as “provider identity cannot change after creation” or “a refresh may advance the observed revision but cannot silently switch repository identity.” The handler owns provider calls, authorization, retry and idempotency because those are orchestration concerns rather than domain facts. This separation follows Microsoft’s distinction between application coordination and domain invariants. citeturn680717search1turn680717search10

### Value objects, services, projections, and events

Repository identity is a strong value-object candidate:

```csharp
public readonly record struct RepositoryIdentity(
    string Provider,
    string Owner,
    string Name);
```

A domain service is appropriate when a rule is genuinely domain-specific but has no natural aggregate owner. For example, **“Can Finding A be treated as the same problem as Finding B?”** may depend on both Findings' repository identities, category and evidence semantics. That rule should not be owned arbitrarily by either Finding; a `FindingRelationshipPolicy` can answer it without performing I/O. Value objects and domain services can encapsulate such rules while remaining infrastructure-independent. citeturn680717search6

Read projections are allowed to cross aggregate boundaries because they do not establish transactional consistency. A “Finding + PR + workspace + search rank” result can be a denormalized query DTO even when those objects are separate write aggregates. Microsoft's CQRS guidance explicitly separates query/read-model concerns from transactional write behavior. citeturn680717search12turn814209search5

Use an outbox only when Epic has a meaningful **atomic delivery requirement**: for example, “once a Finding commits, a message to another process must eventually be emitted even if the Epic process crashes immediately after commit.” An outbox stores the state change and outbound event in one transaction and relays it later. If Markdown indexing is local, reconstructible and retryable from authoritative state, a durable “index work pending” job or periodic reconciliation is simpler and usually sufficient. citeturn814209search0turn814209search1

### Development workflow

A useful Epic workflow is **example → invariant → domain test → use case → EF mapping → SQLite integration test → requirement/documentation update**. For “revise Finding but retain initial evidence,” start with examples such as “Finding F has evidence E1; revising F with E2 leaves E1 intact.” Implement that as a domain test before EF. Then build the handler, map the private collection, test rehydration against SQLite, and finally update the feature requirement to record the rule. This ordering keeps domain logic independently testable while still validating provider behavior against the real database. citeturn680717search4turn886019search2

## EF Core configuration and an EF10-safe Pull Request mapping

`IEntityTypeConfiguration<T>` belongs in the infrastructure project that owns persistence, not in the domain assembly. This preserves the dependency direction described by Microsoft's DDD guidance: infrastructure can depend on domain types; domain types should not depend on EF. citeturn680717search1turn680717search13

For Epic, that suggests:

```text
Epic.Domain
  PullRequests/PullRequest.cs
  PullRequests/RepositoryIdentity.cs

Epic.Infra.Sql
  Configurations/PullRequestConfiguration.cs
  EpicDbContext.cs
```

Use explicit `ApplyConfiguration(new PullRequestConfiguration())` if you want model membership to be obvious and reviewable; use `ApplyConfigurationsFromAssembly(...)` when conventions and assembly ownership are sufficiently strong that automatic discovery is preferable. Both are architecture choices rather than database semantics.

### EF10 compatibility mapping

The supplied EF11 mapping apparently indexes members nested inside repository identity. EF11 explicitly supports expressions such as indexes that traverse complex members; EF10 does not. citeturn506773search27

An EF10-compatible zero-schema-change strategy is to let the **domain expose a rich value object while EF persists scalar backing fields corresponding to the existing columns**.

**Runnable but untested against Epic:**

```csharp
public sealed class PullRequest
{
    private string _provider = null!;
    private string _repositoryOwner = null!;
    private string _repositoryName = null!;
    private string? _forkOwner;
    private string? _forkName;

    private PullRequest() { } // EF materialization

    public PullRequest(
        PullRequestId id,
        RepositoryIdentity repository,
        string reference,
        RepositoryIdentity? fork = null)
    {
        Id = id;
        ChangeRepository(repository);
        Reference = RequireReference(reference);

        if (fork is not null)
        {
            _forkOwner = fork.Value.Owner;
            _forkName = fork.Value.Name;
        }
    }

    public PullRequestId Id { get; private set; }

    public RepositoryIdentity Repository =>
        new(_provider, _repositoryOwner, _repositoryName);

    public RepositoryIdentity? Fork =>
        _forkOwner is null || _forkName is null
            ? null
            : new RepositoryIdentity(_provider, _forkOwner, _forkName);

    public string Reference { get; private set; } = null!;

    private void ChangeRepository(RepositoryIdentity value)
    {
        _provider = value.Provider;
        _repositoryOwner = value.Owner;
        _repositoryName = value.Name;
    }

    private static string RequireReference(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("PR reference is required.")
            : value;
}
```

```csharp
public sealed class PullRequestConfiguration
    : IEntityTypeConfiguration<PullRequest>
{
    public void Configure(EntityTypeBuilder<PullRequest> b)
    {
        b.ToTable("PullRequests");

        b.HasKey(x => x.Id);

        b.Property(x => x.Id)
            .HasConversion(
                id => id.Value,
                value => new PullRequestId(value))
            .ValueGeneratedNever();

        b.Property<string>("_provider")
            .HasField("_provider")
            .HasColumnName("Provider")
            .IsRequired();

        b.Property<string>("_repositoryOwner")
            .HasField("_repositoryOwner")
            .HasColumnName("RepositoryOwner")
            .IsRequired();

        b.Property<string>("_repositoryName")
            .HasField("_repositoryName")
            .HasColumnName("RepositoryName")
            .IsRequired();

        b.Property<string?>("_forkOwner")
            .HasField("_forkOwner")
            .HasColumnName("ForkOwner");

        b.Property<string?>("_forkName")
            .HasField("_forkName")
            .HasColumnName("ForkName");

        b.Property(x => x.Reference)
            .HasMaxLength(128)
            .IsRequired();

        b.HasIndex(
            "_provider",
            "_repositoryOwner",
            "_repositoryName",
            nameof(PullRequest.Reference))
         .IsUnique()
         .HasDatabaseName("UX_PullRequests_Repository_Reference");
    }
}
```

EF supports field-only properties and can read/write backing fields directly, which is precisely what makes this mapping useful for a persistence concern that the domain does not want to expose as scalar setters. citeturn871498search1

The exact `HasColumnName(...)` values must be copied from Epic's current migration snapshot. If the field-only properties use the **same column names, nullability, types, lengths, unique-index name and order** as the current model, the intended migration delta is zero. If any of those differ, the schema-neutral claim fails and the migration test must catch it. EF's migration comparison is the authoritative check. citeturn554850search3

Conceptually, the resulting SQLite DDL is:

```sql
CREATE TABLE "PullRequests" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_PullRequests" PRIMARY KEY,
    "Provider" TEXT NOT NULL,
    "RepositoryOwner" TEXT NOT NULL,
    "RepositoryName" TEXT NOT NULL,
    "ForkOwner" TEXT NULL,
    "ForkName" TEXT NULL,
    "Reference" TEXT NOT NULL
);

CREATE UNIQUE INDEX "UX_PullRequests_Repository_Reference"
ON "PullRequests"
(
    "Provider",
    "RepositoryOwner",
    "RepositoryName",
    "Reference"
);
```

That SQL is **illustrative until the Epic snapshot is inspected**.

### Materialization and encapsulation

EF Core can call parameterized constructors by convention when parameter names/types match mapped scalar properties; private constructors are allowed. EF cannot constructor-bind navigations. Private setters and backing fields are therefore often easier than forcing every aggregate invariant through a persistence constructor. citeturn871498search0

A useful distinction is:

```text
Domain command creation:
public constructor / factory
→ validates creation rules.

EF rehydration:
private constructor + mapped backing fields
→ reconstructs already-valid persisted state.
```

Do not assume methods such as `ChangeRepository()` execute during EF materialization when fields are configured for field access; EF may set backing fields directly. Consequently, invariant tests need both **construction tests** and **rehydration tests**. EF explicitly documents field access during materialization and configurable property access modes. citeturn871498search1

A rehydration test should insert through the domain, clear the change tracker, reload from SQLite, and assert the public domain representation:

```csharp
db.PullRequests.Add(pr);
await db.SaveChangesAsync();

db.ChangeTracker.Clear();

var loaded = await db.PullRequests.SingleAsync();

Assert.Equal(pr.Repository, loaded.Repository);
Assert.Equal(pr.Reference, loaded.Reference);
```

### Complex type, owned entity, converter, or table?

Use a **value converter** for a single-value concept such as `FindingId` or `PullRequestId`. EF converters translate between a model CLR type and provider CLR type; strongly typed keys are explicitly supported. A mutable reference type may additionally require a `ValueComparer` so change tracking can snapshot and compare values correctly. citeturn871498search2

Use an EF **complex type** when the concept has no independent identity and naturally occupies columns/JSON belonging to its parent. Complex types have value semantics, are not independently tracked, cannot have navigations, and cannot map to a separate relational table. citeturn871498search3turn871498search4

Use an **owned entity** when you need entity-like tracking/reference semantics or navigations, while ownership is still intrinsic. Owned entities have hidden identity and behave as entities internally. citeturn871498search3

Use a **separate entity/table** when the child has its own identity/lifecycle, needs independent queries, has large cardinality, or enforcing relational constraints independently is valuable. That is likely appropriate for Finding revision/evidence history if those records need immutable identities and source citations.

### Keys, delete behavior and concurrency

Composite uniqueness such as `(provider, owner, repository, reference)` belongs in the database as a unique index as well as in domain behavior because the database is the final protection against competing writers.

SQLite cannot provide a database-generated `rowversion`-style concurrency token, but EF supports application-managed concurrency tokens, including on SQLite. An integer/Guid version token can therefore be incremented whenever an aggregate changes and included in `UPDATE ... WHERE Version = @oldVersion`; zero affected rows yields an optimistic-concurrency conflict. citeturn886019search0turn886019search17

For a rich aggregate such as Finding, map the domain object directly only while the mapping remains understandable and does not force persistence concepts into business behavior. A separate persistence model earns its cost when domain encapsulation causes extensive EF tricks, when legacy/import storage is materially different, or when query projections need shapes that are actively hostile to the write model. The price is duplicated mapping and more code paths; the benefit is keeping persistence compromises out of domain code. Microsoft’s DDD guidance explicitly keeps infrastructure concerns out of the domain layer. citeturn680717search1

## Vectors from first principles

A vector is simply an ordered list of numbers. An embedding vector is a list whose coordinates are learned so that semantically related input texts tend to be near one another under a chosen distance measure. OpenAI describes embeddings as lists of floating-point numbers whose distances measure relatedness. citeturn639692search0

Consider the query:

```text
q = (1.0, 0.0)

candidate A = (0.8, 0.6)
candidate B = (0.6, 0.8)
```

All three have magnitude `1`.

Cosine similarity is:

```text
cos(q,A) = (1×0.8 + 0×0.6) / (1×1) = 0.8
cos(q,B) = (1×0.6 + 0×0.8) / (1×1) = 0.6
```

So A ranks above B.

For these normalized vectors:

```text
dot(q,A) = 0.8
dot(q,B) = 0.6

cosine-distance(q,A) = 1 - 0.8 = 0.2
cosine-distance(q,B) = 1 - 0.6 = 0.4

Euclidean(q,A) = √((1-.8)² + (0-.6)²) ≈ 0.632
Euclidean(q,B) = √((1-.6)² + (0-.8)²) ≈ 0.894
```

Cosine similarity measures angle, cosine distance reverses that into “smaller is better,” dot product combines direction and magnitude unless vectors are normalized, and Euclidean distance measures straight-line geometric distance. OpenAI's current embedding vectors are normalized to unit length; for those vectors, cosine and Euclidean search produce identical rankings, and cosine similarity can be computed using dot product. citeturn639692search0

Vectors from different embedding models—or different dimensional configurations of one model—should not be casually compared. Similarity only has useful meaning when query and stored vectors inhabit the same learned representation space. OpenAI's current `text-embedding-3-small` defaults to 1,536 dimensions and `text-embedding-3-large` to 3,072; both support reducing dimensions through the API's `dimensions` parameter. citeturn639692search0

A high semantic score does **not** establish domain equivalence. “Retry after a transient HTTP failure” and “duplicate retry sends two writes concurrently” may be semantically close yet describe different defects. Vector similarity should therefore generate candidates; Epic's domain/user decides duplicate identity.

### An Epic paragraph end to end

For a Markdown paragraph:

```text
The verification retries the provider request after HTTP 503
using exponential backoff and preserves the original evidence.
```

the pipeline is:

```text
Markdown text
   ↓
embedding service/model + model version + dimensions
   ↓
float[1536]   (example for text-embedding-3-small default)
   ↓
application SearchChunk.Embedding
   ↓
provider representation
   ↓
distance query
   ↓
ranked SearchResult with source revision + line/chunk location
```

OpenAI's embeddings endpoint produces the floating-point embedding; EF itself does **not** generate embeddings. Microsoft's SQL Server vector documentation likewise states that embedding generation happens outside the database, typically via an embedding service, after which the generated vector is persisted. citeturn639692search0turn639692search1

These concepts should remain distinct:

| Concept | Meaning |
|---|---|
| `float[]` | Ordinary CLR array containing numbers |
| `SqlVector<float>` / `Pgvector.Vector` | Provider/library-specific CLR type |
| `vector(1536)` | Native database column type carrying dimensionality |
| vector index | Separate search structure accelerating nearest-neighbor lookup |

EF Core 10's SQL Server provider maps `SqlVector<float>` to SQL Server's `vector(n)` and translates `EF.Functions.VectorDistance`. pgvector-dotnet instead exposes its own `Vector` CLR type and EF translation over PostgreSQL's `vector` extension. citeturn639692search1turn639692search4

A missing embedding should mean **“not indexed semantically yet”**, not “zero vector.” Keep it nullable or keep a separate indexing state. On text change, content hash change, model-version change or dimension change, the old embedding becomes stale and should be regenerated before it participates in the new index generation.

### Exact and approximate search

Exact nearest-neighbor search computes the chosen distance against every candidate vector and therefore has perfect recall within the filtered candidate set. SQL Server's EF10 `VectorDistance()` path is exact and scans candidates; pgvector likewise performs exact nearest-neighbor search by default. citeturn639692search1turn580477search0

Approximate nearest-neighbor search avoids examining every vector. HNSW uses a multilayer graph and navigates toward promising neighbors; pgvector describes HNSW as offering a stronger speed/recall tradeoff than IVFFlat at the cost of more build time and memory. IVFFlat partitions vectors into lists and probes only selected lists. citeturn580477search0

SQL Server/Azure SQL's current vector index instead uses **DiskANN**, a graph-based ANN design optimized to use SSD storage and relatively little memory. citeturn609249search0turn609249search5

Metadata filtering matters greatly. If an ANN index retrieves global nearest neighbors and `WorkspaceId = X` is applied only afterward, relevant X results may be missed because candidates from other workspaces consumed the ANN search budget. Current SQL vector indexes support iterative filtering in the latest implementation; pgvector 0.8+ supports iterative index scans to search farther when predicates remove candidates. citeturn609249search2turn580477search0

Keyword search remains superior for exact identifiers and lexical tokens such as:

```text
FIND-1742
src/Epic.Infra.Sql/EpicDbContext.cs
ExecuteUpdateAsync
PullRequestConfiguration
```

SQLite FTS5 supports term, phrase, prefix, boolean and relevance-ranked queries including BM25; these signals complement semantic search rather than compete with it. citeturn807426search8

A practical hybrid score can use rank fusion rather than pretending BM25 and cosine numbers share a common scale:

```text
hybrid =
  reciprocal-rank(keywordRank)
+ reciprocal-rank(vectorRank)
+ exact-id/path boosts
```

pgvector's own documentation explicitly identifies reciprocal-rank fusion or reranking as ways to combine vector and textual signals. citeturn580477search1

## Applying search to Epic

### Uploaded Markdown

Example query:

```text
"How do I verify the retry fix?"
```

Suppose workspace `W-42` contains three chunks:

```text
A: verification.md lines 80–97
   "Simulate HTTP 503 twice, then verify the third provider request succeeds..."

B: architecture.md lines 15–30
   "Retries are generally implemented using exponential backoff..."

C: unrelated-workspace/verification.md
   "Retry the provider request..."
```

Expected behavior is that A ranks first, B may appear as supporting context, and C **must never enter the candidate set** because workspace authorization is a hard filter, not a post-search display filter.

The result should carry:

```text
WorkspaceId
DocumentId
RevisionId/content hash
relative file path
chunk start/end location
rank
retrieval method
```

rather than returning a citation-less blob. This preserves exact provenance even if the Markdown subsequently changes.

### Related Findings

Example new Flag:

```text
Provider fetch can execute a duplicate write when a retry overlaps
the first request's timeout.
```

Candidate results might be:

```text
Finding 183: "Retry creates duplicate mutation after timeout"
Finding 411: "Two concurrent verification jobs update the same record"
Finding 72:  "Provider retry uses wrong delay"
```

A vector rank may put 183 first and 411 second. Before calling either a duplicate, the reviewer still needs to establish repository scope, affected operation, trigger conditions, observable failure, relevant revision and whether the proposed fix is actually the same. Vector similarity is retrieval evidence, not the Finding identity rule.

### Supporting evidence

A verification question such as:

```text
"Where does the code prevent a second write after a retry?"
```

should retrieve source chunks identified by immutable/pinned revision:

```text
Repository = org/epic
Revision = 7b42...
Path = src/.../RetryHandler.cs
Lines = 118–145
ContentHash = sha256:...
```

If the working tree later changes, the search result still refers to the evidence that was actually embedded. This is why a chunk should reference a revision identity rather than simply a mutable filesystem path.

## Provider options and the smallest useful experiment

### Current provider capabilities

| Option | Storage/search capability | EF Core 10 situation | ANN status on Nov. 4, 2026 | Epic fit |
|---|---|---|---|---|
| **SQLite + FTS5** | Native lexical full-text search with BM25 | Use SQL/virtual table alongside EF metadata | N/A | **Excellent baseline**; no provider move citeturn807426search8 |
| **SQLite + exact local vectors** | Vector stored as BLOB; cosine done in-process after metadata prefilter | Ordinary EF10 SQLite mapping | Exact only in prototype | **Best first semantic experiment** |
| **SQLite Vec1** | SQLite extension supports exact/ANN modes, cosine/L2, vector BLOBs and metadata columns | No first-class EF SQLite vector translation; use extension/raw SQL | Vec1 ANN uses IVFADC/OPQ | Interesting local path; additional native-extension deployment citeturn807426search0turn807426search2turn886019search1 |
| **Separate search projection** | Any chosen vector engine, rebuilt from source of truth | Persistence/domain DB remains SQLite | Depends on engine | **Best isolation boundary if search grows** |
| **SQL Server 2025** | Native `vector`, exact distance and vector index | Built-in EF10 `SqlVector<float>`, `VectorDistance`, `VectorSearch` | Vector **type/functions GA**; vector index / `VECTOR_SEARCH` **preview on SQL Server 2025** | Do not move Epic solely for prototype ANN citeturn639692search1turn609249search6 |
| **Azure SQL Database** | Native `vector`, exact and DiskANN ANN | Built-in EF10 translation | Vector indexes and `VECTOR_SEARCH` **GA** | Strong managed Microsoft-stack choice citeturn639692search1turn639692search2 |
| **PostgreSQL + pgvector 0.8.7** | `vector`, `halfvec`, exact, HNSW and IVFFlat | `Pgvector.EntityFrameworkCore`; current package documents EF9/10 support | HNSW/IVFFlat available; pgvector 0.8.7 released Oct. 1, 2026 | Strong open-source vector/read-projection choice citeturn580477search1turn580477search2turn639692search4 |

EF's Microsoft SQLite provider currently documents support for SQLite 3.46.1 and later, but it has no native vector CLR mapping or vector-query API equivalent to the SQL Server provider. Consequently, a SQLite vector extension remains provider-specific infrastructure rather than portable EF LINQ. citeturn886019search1turn639692search1

SQL Server 2025 deserves careful status wording. The `vector` type and basic vector functions are GA, but on **SQL Server 2025 itself** the vector index and `VECTOR_SEARCH` remain preview and require `PREVIEW_FEATURES`. In Azure SQL Database, those ANN facilities are GA. citeturn609249search5turn609249search6

The latest SQL vector index uses DiskANN and requires at least 100 non-null vector rows before index creation. citeturn639692search2turn609249search5

pgvector 0.8.7 supports PostgreSQL 13+, exact search by default, and approximate HNSW/IVFFlat indexes. `pgvector-dotnet` documents EF Core 9 and 10 compatibility. citeturn580477search1turn639692search4

### Recommended prototype

Do **not** migrate Epic's source-of-truth database to prove semantic search.

Use:

```text
Epic domain + SQLite source of truth
             |
             | committed revisions / Finding projections
             v
       Search projection
       ├─ SQLite metadata
       ├─ FTS5 keyword index
       └─ embedding BLOBs
              |
              + exact cosine in process
```

That is the smallest experiment because it changes neither aggregate persistence nor the database provider. It also gives Epic a meaningful lexical baseline before vector technology is judged.

Suggested projection schema:

```text
SearchChunk
  Id
  WorkspaceId
  RepositoryId
  SourceKind           Markdown | Finding | Code
  SourceId
  RevisionId
  Path
  StartOffset/Line
  EndOffset/Line
  ContentHash
  Text
  EmbeddingModel
  EmbeddingDimensions
  Embedding
  EmbeddedContentHash
  DeletedAt?
```

`ContentHash + EmbeddingModel + EmbeddingDimensions` is the indexing identity. If all three match the completed embedding record, no work is necessary. A text or model change creates new embedding work; failed work can be retried idempotently; source deletion removes/tombstones the projection. This projection is infrastructure/read-model state, not Finding aggregate state.

### Runnable but untested EF Core 10 prototype

The following sample deliberately avoids pretending SQLite has native EF vector translation.

```csharp
public sealed class SearchChunk
{
    private SearchChunk() { }

    public SearchChunk(
        Guid id,
        Guid workspaceId,
        string sourceId,
        string revisionId,
        string path,
        int startLine,
        int endLine,
        string contentHash,
        string text)
    {
        Id = id;
        WorkspaceId = workspaceId;
        SourceId = sourceId;
        RevisionId = revisionId;
        Path = path;
        StartLine = startLine;
        EndLine = endLine;
        ContentHash = contentHash;
        Text = text;
    }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public string SourceId { get; private set; } = null!;
    public string RevisionId { get; private set; } = null!;
    public string Path { get; private set; } = null!;
    public int StartLine { get; private set; }
    public int EndLine { get; private set; }
    public string ContentHash { get; private set; } = null!;
    public string Text { get; private set; } = null!;

    public string? EmbeddingModel { get; private set; }
    public int? EmbeddingDimensions { get; private set; }
    public byte[]? Embedding { get; private set; }

    public void SetEmbedding(
        string model,
        ReadOnlySpan<float> vector,
        string embeddedContentHash)
    {
        if (embeddedContentHash != ContentHash)
            throw new InvalidOperationException("Embedding is stale.");

        EmbeddingModel = model;
        EmbeddingDimensions = vector.Length;

        Embedding = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector.ToArray(), 0, Embedding, 0, Embedding.Length);
    }
}
```

```csharp
public sealed class SearchChunkConfiguration
    : IEntityTypeConfiguration<SearchChunk>
{
    public void Configure(EntityTypeBuilder<SearchChunk> b)
    {
        b.ToTable("SearchChunks");

        b.HasKey(x => x.Id);

        b.Property(x => x.WorkspaceId).IsRequired();
        b.Property(x => x.SourceId).IsRequired();
        b.Property(x => x.RevisionId).IsRequired();
        b.Property(x => x.Path).IsRequired();
        b.Property(x => x.ContentHash).IsRequired();
        b.Property(x => x.Text).IsRequired();

        b.Property(x => x.EmbeddingModel);
        b.Property(x => x.EmbeddingDimensions);
        b.Property(x => x.Embedding);

        b.HasIndex(x => new
        {
            x.WorkspaceId,
            x.EmbeddingModel,
            x.EmbeddingDimensions
        });

        b.HasIndex(x => new
        {
            x.WorkspaceId,
            x.SourceId,
            x.RevisionId
        });
    }
}
```

Ingestion:

```csharp
public async Task IndexAsync(
    SearchChunk chunk,
    IEmbeddingService embeddings,
    EpicDbContext db,
    CancellationToken ct)
{
    float[] vector = await embeddings.EmbedAsync(chunk.Text, ct);

    chunk.SetEmbedding(
        embeddings.ModelId,
        vector,
        chunk.ContentHash);

    db.Add(chunk);
    await db.SaveChangesAsync(ct);
}
```

Scoped top-k:

```csharp
public async Task<IReadOnlyList<SearchHit>> SearchAsync(
    Guid workspaceId,
    float[] query,
    string model,
    EpicDbContext db,
    CancellationToken ct)
{
    var candidates = await db.Set<SearchChunk>()
        .AsNoTracking()
        .Where(x =>
            x.WorkspaceId == workspaceId &&
            x.EmbeddingModel == model &&
            x.EmbeddingDimensions == query.Length &&
            x.Embedding != null)
        .Select(x => new
        {
            x.Id,
            x.SourceId,
            x.RevisionId,
            x.Path,
            x.StartLine,
            x.EndLine,
            x.Text,
            x.Embedding
        })
        .ToListAsync(ct);

    return candidates
        .Select(x => new SearchHit(
            x.Id,
            x.SourceId,
            x.RevisionId,
            x.Path,
            x.StartLine,
            x.EndLine,
            Cosine(query, Decode(x.Embedding!))))
        .OrderByDescending(x => x.Score)
        .Take(10)
        .ToArray();
}

static float Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
{
    if (a.Length != b.Length)
        throw new ArgumentException("Embedding dimensions differ.");

    double dot = 0, aa = 0, bb = 0;

    for (var i = 0; i < a.Length; i++)
    {
        dot += a[i] * b[i];
        aa += a[i] * a[i];
        bb += b[i] * b[i];
    }

    return (float)(dot / (Math.Sqrt(aa) * Math.Sqrt(bb)));
}
```

The database portion translates conceptually to:

```sql
SELECT
    "s"."Id",
    "s"."SourceId",
    "s"."RevisionId",
    "s"."Path",
    "s"."StartLine",
    "s"."EndLine",
    "s"."Text",
    "s"."Embedding"
FROM "SearchChunks" AS "s"
WHERE "s"."WorkspaceId" = @workspaceId
  AND "s"."EmbeddingModel" = @model
  AND "s"."EmbeddingDimensions" = @dimensions
  AND "s"."Embedding" IS NOT NULL;
```

The exact cosine phase is intentionally client-side. This is viable only while the scoped candidate count is small; the prototype must measure that cost rather than assume it scales.

An integration test can prove the most important security property:

```csharp
[Fact]
public async Task Search_never_returns_chunks_from_another_workspace()
{
    var allowed = Guid.NewGuid();
    var forbidden = Guid.NewGuid();

    await Seed(
        allowed,
        text: "Retry HTTP 503 and verify the third request succeeds.",
        vector: new[] { 1f, 0f });

    await Seed(
        forbidden,
        text: "Retry HTTP 503 and verify the third request succeeds.",
        vector: new[] { 1f, 0f });

    var hits = await sut.SearchAsync(
        allowed,
        new[] { 1f, 0f },
        "test-embedding-v1",
        db,
        default);

    Assert.NotEmpty(hits);
    Assert.All(hits, h => Assert.Equal(allowed, h.WorkspaceId));
}
```

That test must run against SQLite rather than EF's InMemory provider because provider-specific SQL translation and relational behavior are precisely what real-database tests are meant to validate. citeturn886019search2

### Embedding-provider privacy

Sending private Markdown or source code to an external embedding provider is an **architecture/security decision**, not merely an implementation detail. If OpenAI API is used, current OpenAI documentation states that API inputs and outputs are not used for model training by default unless the customer opts in. The `/v1/embeddings` endpoint normally has abuse-monitoring retention of up to 30 days and is eligible for Zero Data Retention for qualifying customers. citeturn109996search0turn109996search2turn109996search3

That does not automatically make external embedding acceptable for Epic. The deployment's confidentiality rules, data residency requirements, contractual restrictions, repository ownership and secret-handling policy still govern whether source may leave the machine. If Epic's product promise is fully local/offline processing, choose a local embedding model and persist the model identifier/version in the projection.

## Recommended target architecture and rollout

The recommended architecture keeps the **transactional domain model, persistence provider, and search provider as separate decisions**:

```text
                  Epic.Application
                         |
       +-----------------+----------------+
       |                                  |
       v                                  v
  Domain aggregates                 Read/search queries
       |                                  |
       v                                  v
 Epic.Infra.Sql                    Epic.Infra.Search
 SQLite source of truth            replaceable projection
       |                           ├─ FTS5
       |                           └─ embeddings
       |
       +---- committed facts/revisions ---->
```

`Epic.Infra.Sql.Legacy` remains an import adapter and should not become a second active model of domain behavior. Search chunks should reference stable domain/revision identities rather than become aggregate-owned children. This keeps ranking algorithms, embedding models and provider-specific vector types outside the domain.

For versions, move to **.NET 10 SDK 10.0.403 + EF Core/SQLite/Design/dotnet-ef 10.0.14**, remapping the Pull Request complex-member index through scalar backing fields and proving that the migration contains zero operations. This minimizes lifecycle risk while retaining the current physical schema. citeturn349407search0turn349407search2turn506773search27

For persistence, retain SQLite unless Epic has already exceeded its operational model. WAL supports concurrent readers and a writer but SQLite remains single-writer, so database-provider migration should be driven by measured contention, HA/remote-database requirements or search scale—not by EF version selection. citeturn554850search8

For search, establish an **FTS5 lexical baseline first**, then add exact embeddings to a replaceable search projection. Only adopt ANN after labeled Epic queries show that exact vector/hybrid retrieval improves useful recall and the corpus is large enough that exact ranking misses the latency target. SQLite's FTS5 already supplies strong lexical search and BM25 without adding a server. citeturn807426search8

A provider move is justified by measured needs:

| Evidence | Stay SQLite/exact | Consider ANN projection/provider |
|---|---:|---:|
| Labeled Epic queries | Vector/hybrid does not materially beat keyword | Hybrid materially improves relevant retrieval |
| Recall@10 | Meets agreed target | Exact baseline good but latency becomes unacceptable |
| p95 search latency | Within interactive target | Exceeds target under realistic corpus/concurrency |
| Write contention | Negligible | Persistent lock/timeouts despite short transactions and WAL |
| Indexing cost | Fits local CPU/storage budget | Re-embedding/query cost materially harms MCP workload |
| Isolation test | 100% workspace isolation | **Still must remain 100%; never trade security for recall** |

I would implement the rollout in three phases. **Phase A** is the foundation: downgrade/pin EF10 LTS, prove zero-schema Pull Request compatibility, add migration/model-drift CI, enable and test SQLite FK/WAL/backup behavior, and create the FTS5 keyword benchmark. **Phase B** adds the separate `SearchChunk` projection, exact embeddings, revision citations, content/model hashes, retryable indexing and the labeled evaluation set. **Phase C** is conditional: if exact search misses the p95 target at the corpus size Epic actually has, benchmark SQLite Vec1, PostgreSQL/pgvector and Azure SQL ANN with the same labeled queries before changing infrastructure.

For evaluation, create perhaps 30–100 representative Epic queries covering exact IDs, paths/symbols, conceptual questions, related Findings and verification evidence. Report **Recall@k** as the fraction of labeled relevant results appearing among the first `k` results, p50/p95 latency, ingestion/re-embedding throughput and storage cost. ANN should be compared with exact search on the same vectors because exact search supplies the retrieval ground truth for ANN recall. pgvector explicitly describes its exact mode as perfect-recall nearest-neighbor search and ANN as a speed/recall tradeoff. citeturn580477search0

Most importantly, run a **cross-workspace isolation suite** independently of relevance metrics: for each allowed workspace query, seed highly similar forbidden-workspace content and assert that it is never returned. Authorization scope belongs in candidate generation, before ranking whenever possible; it must not be a cosmetic filter applied after results have already crossed the security boundary.

## Source register and evidence status

**Microsoft/.NET and EF Core primary sources:** .NET support policy and current downloads establish .NET 10.0.14, SDK 10.0.403, LTS dates, and .NET 11 RC3 status. citeturn349407search0turn349407search2turn396000search0turn396000search1 EF release planning and NuGet package pages establish EF10 support/patching and versions for runtime, SQLite, Design and `dotnet-ef`. citeturn349407search3turn349407search4turn506773search0turn506773search4turn506773search7 EF11's complex-property-index capability and current prerelease state are documented in Microsoft's EF material. citeturn506773search27turn506773search39turn396000search4

**EF architecture/mapping primary sources:** context lifetime and factory behavior, design-time creation, migrations/model-drift checking, constructor binding, backing fields, value converters, complex types, SQLite limitations and real-provider testing are documented by Microsoft. citeturn554850search0turn554850search1turn554850search2turn871498search0turn871498search1turn871498search2turn871498search3turn886019search0turn886019search2

**SQLite primary sources:** SQLite documents WAL's concurrency model, its single-writer property and same-host requirement; SQLite also documents FK activation and FTS5/BM25. Microsoft's SQLite provider documentation supplies connection-string, backup and busy/retry behavior. citeturn554850search8turn554850search9turn807426search8turn554850search5turn554850search6turn554850search7 SQLite's Vec1 project documents its BLOB vector format, cosine/L2 distance, exact and approximate modes, IVF/OPQ configuration and virtual-table query model. citeturn807426search0turn807426search2turn807426search3

**DDD and messaging primary Microsoft guidance:** Microsoft's .NET/Azure architecture material supports the aggregate-root, invariant, application-layer, infrastructure, domain-event and transactional-outbox recommendations used here. citeturn680717search0turn680717search1turn680717search4turn680717search5turn680717search6turn814209search0turn814209search1turn814209search20

**Vector-provider primary sources:** OpenAI's embeddings documentation defines embeddings, current default model dimensions, normalization and recommended cosine behavior. citeturn639692search0 Microsoft's EF10 SQL Server vector documentation and SQL engine documentation establish native vector mapping, exact search, DiskANN, availability status and current index constraints. citeturn639692search1turn609249search0turn609249search5turn609249search6 The pgvector and pgvector-dotnet projects establish exact/HNSW/IVFFlat behavior, PostgreSQL support and EF9/10 .NET integration; pgvector 0.8.7 was released October 1, 2026. citeturn580477search0turn580477search1turn580477search2turn639692search4

**Embedding-provider data controls:** OpenAI's current business-data and API data-control documentation establish default non-training of API content, ordinary abuse-monitoring retention and embeddings' Zero Data Retention eligibility. citeturn109996search0turn109996search2turn109996search3

**Epic-specific evidence:** repository facts in this report are explicitly labeled **Supplied Epic baseline** because the requested checkout was not available to inspect. The EF10 configuration and search code are explicitly labeled **Runnable but untested**; generated SQLite DDL is **illustrative** until it can be compared with Epic's actual migration snapshot.