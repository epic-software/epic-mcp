# Connected mode for Index: technical design

| | |
| --- | --- |
| Document | Technical design of connected mode: local Epic keeps its Index data on a host and reaches it over HTTPS. |
| Feature | Connected mode, first module: Index |
| Status | CP1, CP2, CP3 and CP5 are built and checked inside the tests: against a stub host, a reference host and a test authorization server. CP4 is proposed. Nothing is checked against a real host or a real authorization server. |
| Date | 2026-12-13 00:43 (UTC+01:00) |
| Scope | Included: six Index operations against a host, the HTTP contract a host must offer, sign-in from a PC, the settings, the changes to existing projects. Excluded: the host itself, dossiers and summaries, the Workspace, Reviews and Designer modules, a local copy with sync. |
| Code | `src/Epic.Index`, `src/Epic.Index.Data.Remote`, `src/Epic.Infra.Hosted`, `src/Epic.Modules.Index`, `src/Epic.Mcp.Host`, `tests/Contracts/index-api`, `tests/Epic.ContractTests/ConnectedMode`, `tests/Epic.UnitTests/Hosted`, `tests/Epic.UnitTests/IndexPaging`, `tests/Epic.UnitTests/IndexRemote`, `tests/Epic.Architecture.Tests`, `tests/Payloads` |
| Baseline | `main` at `c068629` (2026-12-11). .NET SDK 11.0.100, target `net11.0`, `ModelContextProtocol` 2.4.1. |

## 1. Purpose and executive summary

* Purpose: let several people work on the same Index data, by letting local Epic use a host as its Index store, without changing what the Index tools look like to Claude.

### 1.1 Executive summary

Local Epic today keeps everything in one SQLite file on one PC. Connected mode adds a second way to run it: with a host address configured, the Index tools send their work to that host over HTTPS, and the local Index tables are left alone. Without the setting, Epic behaves exactly as it does now.

The cut sits just below the tools. The Index tools call two application classes, `IndexCatalogs` and `IndexDocuments`. This design puts an interface in front of each and adds a second implementation that calls the host. Tool names, inputs, outputs and failure kinds stay the same, because the remote implementation raises the same exceptions the local one raises.

The host is not part of this repository. This document specifies what a host must offer: an HTTP contract for six Index operations, and standard OAuth metadata so that local Epic can sign a person in without knowing who operates the host or which identity provider it uses.

The most important failure boundary is the token on the PC. It is the first secret that Epic itself would store. Until now Epic reads tokens from the environment and stores none (`docs/secure-pat.md`).

| Outcome | Mechanism | Guard |
| --- | --- | --- |
| Shared Index data from local Epic | Remote implementations of the Index application operations | No fallback to local Index data when the host is unreachable |
| The same tools in both modes | The cut is below the tools, and failures come back as the existing exceptions | The stored payloads under `tests/Payloads` are replayed in both modes |
| No change without the setting | Composition chooses SQLite or remote at start | The existing test suite passes unchanged |
| Sign-in that knows no provider | The host's metadata names the authorization server | The token is sent to the configured host only and is never logged or returned |

### 1.2 Core concepts and design status

* Vocabulary:
  * **Host**: a server that offers the contract in chapter 4. Its implementation is outside this repository.
  * **Standalone mode**: local Epic as at the baseline, with its own SQLite data.
  * **Connected mode**: local Epic with a host address configured.
  * **The slice**: the six Index operations in 4.1.
  * **Application operations**: the public methods of `IndexCatalogs` and `IndexDocuments`.
  * **Sign-in command**: a command the person runs once on the PC to sign in at the host's authorization server: `Epic.Mcp.Host sign-in`.
* Design status: CP1, CP2, CP3 and CP5 are built (7.1). CP4 is proposed. Statements about existing code were read at the baseline and carry a file reference.
* Contract authority: this document owns the requirements, the HTTP contract and the decisions of connected mode. The tool contracts are owned by the code in `src/Epic.Modules.Index`.
* Evidence qualification: **Built** exists at the baseline. **Proposed** is asked for here. **Unknown** has a gate that names when it must be settled.

## 2. Requirements and scenarios

### 2.1 Requirement inventory

| ID | Category | Observable requirement |
| --- | --- | --- |
| REQ-C01 | Functional | In connected mode a signed-in person lists indexes, lists sources, creates an index and a folder, uploads a document and reads it, all against the host. |
| REQ-C02 | Architecture | Names, inputs and outputs of the Index tools are the same in standalone and connected mode. |
| REQ-C03 | Architecture | Without a host address, local Epic behaves as at the baseline. |
| REQ-C04 | Failure | When the host cannot be reached, an Index operation reports that. It never answers from local Index data. |
| REQ-C05 | Failure | An upload repeated with the same upload ID and content returns the same receipt. A write whose answer is lost is reported as outcome unknown. |
| REQ-C06 | Architecture | In connected mode an Index operation outside the slice is refused with a clear message. None reads or writes local Index tables. |
| REQ-C07 | Security | A host address that is not HTTPS stops local Epic at start with a clear message. |
| REQ-C08 | Security | The access token is sent only to the configured host. It never appears in a log line, a tool result, an error message or the model's context. A redirect to another origin is not followed. |
| REQ-C09 | Security | Tokens at rest are protected by the operating system for the current user. No token is written to the database, a configuration file or the environment. |
| REQ-C10 | Security | Sign-in uses the authorization code flow with PKCE and a loopback redirect. The authorization server comes from the host's metadata. The resource named in the metadata must have the origin of the configured host address. |
| REQ-C11 | Failure | Without a usable sign-in, an Index tool answers "sign-in required" and names the command to run. The host process started by the MCP client never opens a browser. |
| REQ-C12 | Testability | One set of fixtures describes the HTTP contract. It is replayed against the remote implementations in this repository and is published for a host to replay. |
| REQ-C13 | Architecture | The remote project references no SQLite or EF Core package. `Epic.Index` gains no HTTP dependency. Architecture tests guard both. |
| REQ-C14 | Security | The connector sends no value that the host must own: the acting person, the upload fingerprint, a document ID, a timestamp. |
| REQ-C15 | Security | An answer from the host is treated as untrusted input: it has a size limit, it is validated against the expected shape, and document text from it stays marked as third-party text. |
| REQ-C16 | Functional | In connected mode a list is read whole however many entries it has: the host answers it in pages, and no page is larger than local Epic asked for, unless one entry alone is. |

### 2.2 Scenario inventory

| ID | Trigger and precondition | Expected behaviour | Failure or boundary case | Requirements |
| --- | --- | --- | --- | --- |
| SC-C01 | Local Epic starts without a host address | Baseline behaviour | A host address with `http:`: Epic does not start | REQ-C03, REQ-C07 |
| SC-C02 | A signed-in person uploads a document in connected mode | A receipt with a document ID; nothing new in the local database | The host is stopped: unavailable; nothing is stored locally | REQ-C01, REQ-C04 |
| SC-C03 | The same upload is sent again | The same receipt, `Created` is false | The same upload ID with other content: conflict | REQ-C05 |
| SC-C04 | The connection drops after the host stored an upload | Outcome unknown; the repeat settles it | An index or folder creation with a lost answer: the repeat answers conflict, which tells the person it was stored | REQ-C05 |
| SC-C05 | A person asks for a dossier list in connected mode | Refused with "not available in connected mode yet" | None | REQ-C06 |
| SC-C06 | A person who never signed in calls an Index tool | "Sign-in required" with the command | The refresh fails after the sign-in expired: the same answer | REQ-C11 |
| SC-C07 | The person runs the sign-in command | The browser opens at the authorization server from the host's metadata; the token cache is written | The metadata names a resource on another origin than the configured address: sign-in stops before the browser opens | REQ-C09, REQ-C10 |
| SC-C08 | The host answers a request with a redirect to another origin | The request fails as unavailable; the token is not sent again | The host answers 401 to a cached token: one silent refresh, then sign-in required | REQ-C08, REQ-C11 |
| SC-C09 | The host answers with a body above the limit or of the wrong shape | Unavailable, with a logged reason that contains no body text | None | REQ-C15 |
| SC-C10 | An index holds more documents of the longest size than fit in one answer, and a person lists its sources | Every document and folder is listed | The host keeps naming a next page: unavailable once the pages together pass the bound on their bytes or on their number, or at once when a cursor comes back | REQ-C15, REQ-C16 |

## 3. System at a glance

### 3.1 Key processes

* *Local host (built).* `Epic.Mcp.Host` composes the modules and serves them over stdio. The MCP client starts it.
* *Index tools (built).* `IndexTools` in `Epic.Modules.Index` checks the action (`index.read` or `index.write`), calls an application operation and maps failures through `IndexFailures.Classify`.
* *Index application operations (built).* `IndexCatalogs` and `IndexDocuments` in `Epic.Index` validate input and call the store ports.
* *SQLite Index store (built).* `Epic.Index.Data.Sql`.
* *Remote Index operations (built).* `Epic.Index.Data.Remote`: implementations of the application operations that call the host.
* *Host connection (built).* `Epic.Infra.Hosted`: one place that knows the host address, creates the HTTP client and supplies the access token.
* *Sign-in command (built).* `Epic.Mcp.Host sign-in`: signs the person in and writes the token cache.

### 3.2 Visual representation

Solid edges exist at the baseline. Dotted edges are proposed.

```mermaid
flowchart TB
  client["MCP client"]
  person["Person"]
  subgraph pc["Person's PC"]
    local["Local host (stdio)"]
    tools["Index tools"]
    app["Index application operations"]
    sqlite["SQLite Index store"]
    remote["Remote Index operations"]
    conn["Host connection: address, HTTP client, token"]
    signin["Sign-in command"]
    cache["Token cache, protected by the OS"]
  end
  host["Host: Index API and OAuth metadata"]
  as["Authorization server named by the host"]
  client --> local
  local --> tools
  tools --> app
  app --> sqlite
  tools -. "connected mode" .-> remote
  remote -.-> conn
  conn -. "HTTPS, bearer token" .-> host
  conn -. "read, refresh" .-> cache
  person -. "runs once" .-> signin
  signin -. "metadata" .-> host
  signin -. "code flow with PKCE" .-> as
  signin -. "write" .-> cache
```

### 3.3 Dependency graph

```mermaid
flowchart TB
  hostp["Epic.Mcp.Host (built)"]
  mod["Epic.Modules.Index (built, changed)"]
  idx["Epic.Index (built, changed)"]
  dom["Epic.Index.Domain (built)"]
  sql["Epic.Index.Data.Sql (built)"]
  rem["Epic.Index.Data.Remote (built)"]
  con["Epic.Infra.Hosted (built)"]
  cmd["Sign-in command (built, part of Epic.Mcp.Host)"]
  hostp --> mod
  hostp --> con
  mod --> idx
  mod --> sql
  mod --> rem
  mod --> con
  idx --> dom
  sql --> idx
  rem --> idx
  rem --> dom
  rem --> con
  cmd --> con
  cmd --> hostp
```

The project names follow the repository: `.Data.` marks an adapter of one module, as `Epic.Workspace.Data.Providers` shows, and `Epic.Infra.` marks infrastructure that no module owns. `Epic.Index.Data.Remote` is an adapter beside `Epic.Index.Data.Sql`; unlike that one it implements the application interfaces and not the store ports (DEC-C01). `Epic.Infra.Hosted` is not specific to Index, so a later module can use the same sign-in. An earlier draft called them `Epic.Index.Remote` and `Epic.Hosted.Connection`; with these names the architecture test for adapters applies to both without a change. The host project references `Epic.Infra.Hosted` for one purpose: it validates the address at start and hands the settings to the module.

### 3.4 Components and ownership

| Component | Responsibility | State owned | Allowed dependencies |
| --- | --- | --- | --- |
| `Epic.Index` (built, changed) | Index rules. Gains one interface per application class in the slice | None | As at the baseline |
| `Epic.Modules.Index` (built, changed) | Chooses SQLite or remote at composition. Three write tools become asynchronous | None | As at the baseline, plus `Epic.Index.Data.Remote` |
| `Epic.Index.Data.Remote` (built) | Calls the Index API and maps answers to the results and exceptions of `Epic.Index`. Refuses the operations outside the slice | None | `Epic.Index`, `Epic.Index.Domain`, `Epic.Infra.Hosted` |
| `Epic.Infra.Hosted` (built) | The validated host address, the one HTTP client, the sign-in (discovery, code flow, token endpoint), the kept sign-in and the access token it supplies | The kept sign-in | `HttpClient`; no project; one package, the data protection of the Windows account |
| Sign-in command (built) | `sign-in` and `sign-out` of the program `Epic.Mcp.Host`: reads the options, opens the browser, prints the outcome. The work is in `Epic.Infra.Hosted` | None | `Epic.Infra.Hosted`, `Epic.Modules.Index` for the path that starts the sign-in |
| `Epic.Index.Data.Sql` (built, unchanged) | Stores Index data in standalone mode | The Index tables | As at the baseline |

* Reuse decision: the tools, the failure classification, the result records and the exceptions are reused as they are. Only the implementation behind the application operations is new.
* Trust boundaries:
  * Local Epic to the host: the host is the authority. It validates every request again and owns the values named in REQ-C14.
  * The host to local Epic: answers are untrusted input (REQ-C15).
  * The model to the token: the model never sees it. The token lives below the tools.
* Existing rules that apply:
  * `LayeringTests.FeatureProjects_DoNotDependOnAdaptersOrOtherFeatureImplementations` and `IndexModuleTests.FeatureProject_DoesNotBuildTheFrontendOrReferenceTheMcpSdk` keep `Epic.Index` free of adapters and of the MCP SDK.
  * `LayeringTests.HttpClientAndPrimaryHandlers_BelongToProviderTransportFactories` scans every source file under `src` and allows an HTTP client only in the provider transport. A client for the host fails that test as it stands. The test now names one more factory, `HostTransport.CreatePrimaryHandler` in `Epic.Infra.Hosted`, the only other place that creates a client.
  * `LayeringTests.Host_ReferencesModuleEntryPointsRatherThanTheirAdapters` names `Epic.Infra.Hosted` beside the contracts, because the host project reads and validates the two settings.
  * New with CP2: `HostConnection_DependsOnNoOtherProjectOrPackage`, `RemoteIndexAdapter_ReachesNoLocalStorage` and `IndexApplication_HasNoHttpDependency` (REQ-C13).

### 3.5 Representative flow

Upload in connected mode (SC-C02):

1. Claude calls `index_upload` on local Epic with a new upload ID.
2. The tool checks `index.write` and calls the upload operation, which is the remote implementation.
3. The remote implementation asks the host connection for a client. The connection attaches the access token from the cache and refreshes it first when it is about to expire.
4. The host validates the token, applies its own rules and stores the document. It answers with the receipt.
5. The remote implementation validates the answer and returns the receipt. The tool returns the same result as in standalone mode.
6. Failure path: when no answer arrives, the remote implementation raises the outcome-unknown failure. The person repeats the upload with the same upload ID.

## 4. Interaction contracts

### 4.1 Operation inventory

Inputs and results are the existing records of `Epic.Index` (`IndexRecords.cs`, `UploadCommand.cs`).

| ID | Operation | Application operation at the baseline | Result | Failure behaviour |
| --- | --- | --- | --- | --- |
| OP-C01 | List workspaces and indexes (`index_catalog`) | `IndexCatalogs.CatalogAsync` | `IndexCatalog` | Unavailable |
| OP-C02 | List folders and documents (`index_sources`) | `IndexCatalogs.SourcesAsync` | `IndexSources` | Not found |
| OP-C03 | Create an index (`index_create`) | `IndexCatalogs.CreateIndex` | `IndexEntry` | Validation; conflict when the key exists |
| OP-C04 | Create a folder (`index_folder_create`) | `IndexCatalogs.CreateFolder` | `IndexFolder` | Validation; not found; conflict when the name exists |
| OP-C05 | Upload a document (`index_upload`) | `IndexDocuments.Upload` | `UploadResult` | Validation; destination not found; conflict; outcome unknown |
| OP-C06 | Read a document (`index_document_read`) | `IndexDocuments.ReadMarkdownAsync` | The Markdown text | Not found |

* Compatibility baseline: the Index tool contracts at `c068629`.
* Examples: the stored payloads under `tests/Payloads/index_catalog`, `index_sources`, `index_create`, `index_folder_create`, `index_upload` and `index_document_read`.

### 4.2 Index API

Settled in CP2. A host that offers connected mode implements these paths under its address. The fixtures in `tests/Contracts/index-api` are the authority for bodies and answers; their README states the format and how a host replays them.

| Operation | Method and path | Permission |
| --- | --- | --- |
| OP-C01 | `GET /api/index/catalog?maxBytes=…` | `index.read` |
| OP-C02 | `GET /api/index/{workspaceId}/{shortKey}/sources?maxBytes=…` | `index.read` |
| OP-C03 | `POST /api/index/{workspaceId}` | `index.write` |
| OP-C04 | `POST /api/index/{workspaceId}/{shortKey}/folders` | `index.write` |
| OP-C05 | `PUT /api/index/{workspaceId}/{shortKey}/uploads/{uploadId}` | `index.write` |
| OP-C06 | `GET /api/index/{workspaceId}/{shortKey}/documents/{documentId}` | `index.read` |

* Every path requires a bearer token. The host decides who the person is and what they may do. No request field names the caller.
* Bodies are JSON forms of the existing records, with the names in camel case. The exact field names are fixed by the fixtures of REQ-C12. A successful answer has status 200. The contract has no version marker (DEC-C08).
* A path segment that local Epic builds from input is escaped, and a short key or document ID that is empty, `.` or `..` is refused before anything is sent.
* OP-C05 uses `PUT` with the upload ID in the path, because the operation is already safe to repeat. The host computes the fingerprint.
* OP-C06 returns the whole text. Cutting it into parts stays in the tool layer, where `IndexReads` does it at the baseline.
* A failure answer carries its kind, a message for the person and, for a write, whether anything was stored:

| Failure kind | Status | Raised in local Epic as |
| --- | --- | --- |
| Validation | 400 | `IndexRuleException` |
| Missing or invalid token | 401 | Sign-in required (new) |
| Not allowed | 403 | Not authorized, through the existing envelope |
| Not found | 404 | `IndexNotFoundException`, or `UploadDestinationNotFoundException` for OP-C05 when the answer states that nothing was stored |
| Conflict | 409 | `IndexConflictException`, or `UploadConflictException` for OP-C05 when the answer states that nothing was stored |
| Outcome unknown at the host's store | 500 with outcome unknown | `IndexCommitUnknownException` |
| Storage unavailable | 503 | `IndexStorageException` |
| Request too large | 413 | `IndexRuleException` |
| Throttled | 429 | `IndexStorageException` |
| Any other failure of a write with status 500 or higher, unless the answer states that nothing was stored | 5xx | `IndexCommitUnknownException` |
| A write answered with a 2xx status other than 200, or with 200 and a body of the wrong form | 2xx | `IndexCommitUnknownException` |
| No answer to a write that may have arrived | None | `IndexCommitUnknownException` |
| No connection for a write | None | `IndexStorageException`, nothing was stored |
| No answer to a read, or an answer to a read that fails REQ-C15 | None | `IndexStorageException` |

The rows after 503 were added in CP2, when the adapter was built against the fixtures.

A refused upload has two outcomes at the baseline: rejected before the upload began (a workspace that does not exist) and not committed (an index or a folder that does not exist, another upload with the same ID). The host states which one in `writeOutcome`, and local Epic passes that on. Until the review of the host of 2026-12-12 the adapter derived it from the status alone and reported every 404 and 409 of an upload as not committed, also where the host said rejected.

**Size of an entry of a list.** Local Epic reads at most `IndexApi.MaximumAnswerBytes` of an answer (REQ-C15), and a page of a list holds at least one entry (see "Paging of a list" below). So what one new entry adds to a list has a bound, wherever the application layer `Epic.Index` creates the entry:

* A new index: a title of at most 200 and a description of at most 2,000 characters (`KnowledgeIndex.Create`).
* A new folder: a name of at most 255 (`Folder`).
* A new upload, also a source that is uploaded to a dossier, because it is listed with the sources of its index: a filename of at most 255, a title of at most 200 when one is sent, and a description of at most 2,000 (`MarkdownDocument.Admit`).

A longer value is refused as a validation failure. The lengths count UTF-16 code units, as the bound of a summary does. What was stored earlier is still read. In connected mode local Epic sends the values on unchecked, and the host refuses them when it runs this application layer; no fixture holds a host to that.

Limits of this slice:

* The number of entries has no bound: indexes over all workspaces in OP-C01, and documents and folders of an index in OP-C02. With entries of the longest size, about 700 documents or about 790 indexes fill an answer when their text is outside ASCII, and about 4,000 and 4,500 when it is ASCII. That is why both lists are answered in pages, as described below. Against a host that does not page, a list above the limit is reported as unavailable.
* An upload that was stored before the bounds with a longer value, and whose answer was lost, is refused when it is repeated, where it used to get its receipt.
* The descriptions of the tools do not state the bounds; a caller learns them from the refusal.

**Paging of a list.** Built as CP5 (DEC-C13, REQ-C16). OP-C01 and OP-C02 answer with one page of their list, and local Epic asks for page after page until the list ends.

* Request. Both paths take two query parameters. Their names are written as here, and local Epic sends them so; whether a host also reads a name in another letter case is the host's. A request without a token is answered with 401 whatever its query (4.3): the sign-in asks for the catalog without `maxBytes`.

| Parameter | Meaning | Rule |
| --- | --- | --- |
| `maxBytes` | The largest body that local Epic wants for this page | Required, once. A whole number from 1 to 2147483647, in at most ten digits and nothing else |
| `after` | The cursor that the page before named in `next` | Left out for the first page, and given at most once. 1 to 256 characters |

* Answer. The members of the list, which hold the entries of this page, and one more: `next`, the cursor of the page that follows. `next` is null when no entry follows. Local Epic also takes an answer without `next` as the last page, which is what a host without paging gives. The records are `IndexCatalogPage` and `IndexSourcesPage` in `Epic.Index`. A value of a parameter that breaks its rule is refused as a validation failure (`IndexPageRequest.Read` in `Epic.Modules.Index`).

```json
{ "folders": [], "documents": [ { "id": "4t9k2m7x" } ], "next": "d.4t9k2m7x" }
```

* What a page holds. The host fills a page in the order of the list for as long as the body stays within `maxBytes`. While entries remain, a page holds at least one, also when that entry alone is larger. A host may give less than was asked for and never gives more: the function of this repository gives at most 4 MiB (`IndexListPages.MaximumPageBytes`). The fixtures hold a host to the small case only: a list of a few hundred bytes that is asked for with 4 MiB comes in one page. Local Epic asks for 4 MiB (`IndexApi.PageBytes`), less than half of `IndexApi.MaximumAnswerBytes`. With entries of an ordinary size, about 200 bytes, that is about 20,000 entries in a page, so nearly every list is one request. With entries of the longest size it is about 280.
* Order. Inside one list the order is the host's. Of the two lists of an answer, the host sends the one whose entries refer to the other first: indexes before workspaces, documents before folders. The pages are not one snapshot. An entry that is created while local Epic reads may be missing from the list. No entry is listed twice, and none that was there at the start is missing. Because the list that is referred to is read last and nothing is deleted, every listed index has its workspace in the list and every listed document its folder.
* Cursor. Local Epic does not interpret a cursor: it sends back what it got, escaped as a query value. A host refuses a cursor that it cannot place with a validation failure whose message says to read the list again.
* Assembly. `RemoteIndexCatalogs` asks for the first page and then for the page after each `next` (`IndexApi.ReadListAsync`), and joins the entries in the order they arrive. `IIndexCatalogs` and the tools do not change: a tool still returns the whole list. Each page is one answer under REQ-C15, and it is read once more after a transient failure, as every read is (DEC-C07).
* A host that does not end its list. Local Epic stops and reports unavailable in five cases: a page that names a `next` and holds no entry, a cursor that is empty or longer than 256 characters, a cursor that an earlier page of the same read named, pages of one list that together are larger than 100 MiB (`IndexApi.MaximumListBytes`), and a list in more than 1,000 pages (`IndexApi.MaximumListPages`). The last two bound a host that gives a new cursor with every page: without the bound on pages, pages of a hundred bytes would be followed for about a million requests before their sizes add up to the first bound.
* A host without paging. It ignores the two parameters and answers with the whole list and no `next`. Local Epic takes that as the only page, so such a host works for every list that fits in one answer.
* A local Epic without paging. It sends no `maxBytes`. A host with paging refuses that request with a validation failure whose message says that this host answers a list in pages and that local Epic must be updated. It does not answer with the first page, which such a local Epic would show as the whole list. Connected mode is not released, so neither older side is in use anywhere, and the contract still has no version marker (DEC-C08).
* What this repository offers a host. `IndexListPages.Cut` in `Epic.Modules.Index` is a public function that cuts one page out of a whole list: it measures each entry in the JSON form of the contract, and its cursor names the list and the identity of the last entry it sent, for example `d.4t9k2m7x` for a document. `IndexPageRequest.Read` reads the two parameters. The reference host of the tests uses both, and a host over the open application layer can use them as it uses `IndexFailures.Classify`. The function takes lists in which no two entries have the same identity and which come in the same order for every page of one read; the Index operations give such lists, and the function does not check it.
* Fixtures. Every request for a list states `maxBytes` in its `query`, and every list in an answer has `next`. `16` to `19` show each list in two pages. They are asked for with `maxBytes=1`, so every page holds exactly one entry whatever the host's JSON looks like, and a host can replay them. A cursor is a placeholder, as the two IDs are. The `connector` of the file with the last page is the whole list. `20` and `21` are requests that local Epic does not send, and have no `connector`: a list asked for without `maxBytes`, and a page asked for after a cursor that the host cannot place.

Limits of the paging:

* A host that uses the function of this repository reads the whole list from its store for every page. A store that reads one page is a later change behind the same contract, because the cursor is opaque.
* A host that limits the requests of a person counts every page.
* A host that lets a title change puts its lists in the order of titles, so a title that changes while local Epic reads can make one entry appear twice or not at all. No operation of the slice changes a title.
* The result of a tool is still the whole list, in connected mode as in standalone mode. Paging the tools is not part of this.
* A list above 100 MiB in total is reported as unavailable. That is about 7,000 documents of the longest size, or about 500,000 of an ordinary size. So is a list in more than 1,000 pages, which a host reaches only with pages far smaller than local Epic asks for.
* The 100 MiB count the answers that local Epic uses. An answer that is given up before the one repeat of a read (DEC-C07) is not counted, so a host that fails every first attempt with a large body makes local Epic receive up to twice the answer limit for each of the 1,000 pages. The time of a read has no bound of its own either: each request has the time limit of the connection, and the call ends when its caller cancels it.
* The SQL store orders indexes by title and then by key, without the workspace. Two indexes with the same title and the same key in two workspaces have no fixed order between them, so a host could give them in another order for the next page, and one of the two would then be missing or listed twice. Not seen: SQLite gives them in the same order every time. An order that ends in the workspace removes it and is not part of this change.

Because the same exceptions come back, the classification and the tool results stay as they are. One exception is new: `IndexAccessDeniedException` in `Epic.Index` carries a refusal by the host and the sign-in requirement, and is classified as Forbidden. The classification moved from `IndexToolEnvelope` to the public `IndexFailures.Classify`, so that a host can answer over HTTP with the same failure records.

### 4.3 What sign-in requires from a host

Settled in CP3, against a test authorization server. A real authorization server is first used in CP4.

* A request for `GET /api/index/catalog` without a token is answered with 401 and a `WWW-Authenticate: Bearer` header whose `resource_metadata` parameter is the address of the host's protected-resource metadata (RFC 9728). That address is on the host's origin. Local Epic reads no metadata from anywhere else.
* The metadata names the `resource`, at least one authorization server, and in `scopes_supported` the scopes that its tokens are for. Local Epic requests exactly those, and with them `offline_access` when the authorization server lists that scope in its own `scopes_supported` (DEC-C12). The resource has the origin of the host address. Its path is not compared: a host may describe its MCP endpoint as the resource while local Epic calls the Index API beside it.
* Local Epic signs in at the first authorization server that is named. That server publishes metadata at one of the standard places (RFC 8414, or OpenID Connect Discovery), with an `issuer` identical to the name the host gave, and HTTPS endpoints.
* The authorization server supports the authorization code flow with PKCE (S256) for a public client. A server that lists its PKCE methods must list S256. A server that lists none is accepted, because some servers that support S256 do not list it; local Epic always sends an S256 challenge.
* The authorization server accepts the redirect address `http://127.0.0.1:{port}/callback`, with a port that local Epic chooses at each sign-in (RFC 8252, section 7.3). The operator registers `http://127.0.0.1/callback` for the client.
* A server that states `authorization_response_iss_parameter_supported` must name itself in its answer (RFC 9207). An answer that names another issuer is refused in every case.
* The operator of the host gives the person a client ID for local Epic. It is not a secret. It holds letters, digits and `- . _ ~ : / @`.
* Local Epic sends no `resource` parameter (RFC 8707). The scopes that the host names decide what the token is for, and the host checks the audience of every token (DEC-C11).

Local Epic needs nothing else. It contains no address, tenant or provider name of any host.

### 4.4 Settings

Built in CP2.

| Setting | Meaning | Secret |
| --- | --- | --- |
| `EPIC_HOSTED_URL` | The host address. Present: connected mode. Absent: standalone mode. Must be HTTPS. | No |
| `EPIC_HOSTED_CLIENT_ID` | The client ID that the host's operator issued for local Epic | No |

* Both are read once at start, in the host project, as `MCP_MODULES` is read at the baseline (`Program.cs`). The module receives the validated value through its constructor, as `WorkspaceModule` receives its settings at the baseline (`ModuleCatalog.cs`).
* An address that is not an HTTPS origin, or a missing client ID, stops the start with `MOD003`. The message names the setting and the problem and does not repeat the value.
* They are documented in `docs/security-configuration.md`.
* No setting holds a token.
* The person signs in with `Epic.Mcp.Host sign-in --host <address> --client-id <client ID>` and out with `Epic.Mcp.Host sign-out` and the same options. An option that is left out is read from the setting of the same meaning. When a tool reports that sign-in is required, its message holds the complete command line.

### 4.5 Changes to existing code

* `Epic.Index`: one interface for the four operations of `IndexCatalogs` in the slice and one for the two of `IndexDocuments`. `CreateIndex`, `CreateFolder` and `Upload` are synchronous at the baseline (`IndexCatalogs.cs:30`, `IndexCatalogs.cs:40`, `IndexDocuments.cs:23`) and become asynchronous on the interfaces, because a remote call must not block.
* `Epic.Modules.Index`:
  * `IndexTools` and `IndexReads` take the interfaces where they take the concrete classes at the baseline (`IndexTools.cs:27`, `IndexReads.cs:10`).
  * The tool methods `Create`, `CreateFolder` and `Upload` return a task (`IndexTools.cs:134`, `148`, `176`). The wire contract does not change.
  * `IndexModule.ConfigureServices` registers the SQLite-backed or the remote operations. `IndexModule.InitializeAsync` checks the SQLite schema only in standalone mode.
* The classes outside the slice, `IndexSummaries` and `IndexDossiers`, keep their constructors. In connected mode their store ports get implementations that refuse every call with the message of SC-C05 (DEC-C06).
* The SQLite-backed operations stay synchronous inside and return completed tasks.
* No tool is added, removed or renamed. No tool changes its visibility.
* `Epic.Mcp` and `Epic.Mcp.Hosting`: `WithToolBoundary` and `AddEpicServer` have a second form for a host that serves several people, which takes a function that describes the cause of a failure. The message of a failure is written for the caller and may repeat what the caller sent, and so may the text of its cause. With the second form the boundary logs every failed tool call itself and without such text: a classified failure with its code and kind (event 3103), any other failure as unclassified (event 3104), each with the described cause and with neither a message nor an exception. The scope of a call then names the tool only when it is registered and the request ID only when it is a number. A failure that no tool classified is handed to the SDK as one that holds only the description; a failure of the protocol is handed on as it is, because the SDK gives its message to the client. What the boundary does not control: the SDK logs for itself, at warnings and errors, a call of a tool that does not exist with the name the client sent, the message of a failure of the protocol, and a resource that cannot be read with its address. A host that must keep those out of its log turns the log categories of the SDK off, and loses no failed tool call by that. Local Epic keeps the first form and event 3101, where the person who reads the log is the person who sent the text.

## 5. State and failure

### 5.1 State and lifecycle

| State | Owner | Lifetime |
| --- | --- | --- |
| Index data in connected mode | The host | The host's concern |
| Local Index tables | Local Epic's SQLite file | Untouched in connected mode. Used again when the setting is removed. |
| Kept sign-in (token cache) | `Epic.Infra.Hosted`, in the local application data of the person: one file per host and client ID, encrypted for the Windows account | Written by `sign-in`. Renewed by every running local Epic of that person, one at a time. Removed by `sign-out`, and when the authorization server refuses the refresh token. |
| Access token in memory | The local host process | For one request. The kept sign-in is read again for the next one, so a sign-in or a renewal by another process is used at once. |

* Connected local Epic keeps no Index state.
* Switching modes moves no data. A document uploaded in standalone mode is not on the host, and the reverse.
* Workspaces are not connected. `index_catalog` returns the host's workspaces, and `workspace_catalog` keeps returning the local ones. An Index operation works for a workspace ID that the host knows. This is a known limit of the first module and is visible to the person (DEC-C09).

### 5.2 Failure behaviour

| Failure | Behaviour |
| --- | --- |
| Host unreachable when local Epic starts | Local Epic starts. Index operations report unavailable when called. |
| Host unreachable during a read | Unavailable. No local data is returned. |
| No answer to a write | Outcome unknown. The person repeats an upload with the same upload ID. |
| Token cache missing, unreadable or expired without a refresh | Sign-in required, with the command to run. |
| 401 with a token from the cache | One silent refresh and one repeat of the request, also for a write, because a request refused with 401 was not carried out. Then sign-in required. |
| 403 | Not authorized. The message says that the host refused, so the person does not look at local permissions. |
| The token cache cannot be protected on this operating system | The sign-in command refuses before it opens a browser and says so. |
| The authorization server cannot renew the sign-in now (unreachable, or an answer that is neither tokens nor a refusal) | Unavailable. Nothing was sent to the host, so a write stored nothing. The kept sign-in stays. |
| The authorization server refuses the refresh token | The kept sign-in is removed. Sign-in required. |
| Two local Epics of one person renew at the same time | One renews. The other waits for it and uses the result, because a refresh token is often valid once. |

## 6. Decisions

| ID | Question | State | Decide by |
| --- | --- | --- | --- |
| DEC-C01 | Where the cut sits | Decided on 2026-12-12: at the application classes | Done |
| DEC-C02 | What the connector speaks to the host | Decided with DEC-C01: an HTTP API for Index | Done |
| DEC-C03 | Which OAuth client signs the person in | Decided in CP3, against the proposal: the flow is implemented in `Epic.Infra.Hosted`. The client in the MCP SDK cannot be used, and no library was added. To be confirmed by the owner. | Done |
| DEC-C04 | Where sign-in runs | Decided in CP3: the commands `sign-in` and `sign-out` of the program that is already installed | Done |
| DEC-C05 | How the token cache is protected | Decided in CP3: the data protection of the Windows account. Other operating systems are refused. | Done for Windows |
| DEC-C06 | How operations outside the slice are refused | Decided in CP2: refusing implementations of their store ports | Done |
| DEC-C07 | Whether the connector repeats a request by itself | Decided in CP2: reads once more after a transient failure; writes never | Done |
| DEC-C08 | How the HTTP contract is versioned | Decided in CP2: no version marker until a second version exists; a host may add members | Done |
| DEC-C09 | How workspace IDs line up between the PC and a host | Unresolved. Out of scope for the first module. | After CP4 |
| DEC-C10 | Which redirect address the sign-in uses | Decided in CP3: `http://127.0.0.1:{port}/callback` | Confirm in CP4 |
| DEC-C11 | Whether the sign-in names the resource to the authorization server (RFC 8707) | Decided in CP3: it does not | Confirm in CP4 |
| DEC-C12 | Who asks for a sign-in that can be renewed | Decided after CP3: local Epic, when the authorization server offers it | Confirm in CP4 |
| DEC-C13 | How the two lists of the contract are paged | Decided by the owner on 2026-12-13, as proposed: pages of a size in bytes that local Epic asks for, continued with a cursor | Resolved |

Rationale and consequences:

* **DEC-C01.** The store ports take domain objects and a fingerprint that the caller computed. A host cannot trust either from a client. The application operations take plain input and return plain records, so a host can run every rule itself.
* **DEC-C02.** The alternative is to let local Epic call the host's MCP tools. That would reuse the SDK's sign-in directly, but tool results are shaped for a model: text cut into parts and wrapped in an envelope. Mapping them back to records would put a second parser in the connector. Consequence: the host offers two surfaces, and sign-in needs DEC-C03.
* **DEC-C03.** The proposal was the generic client in `ModelContextProtocol.Core` 2.4.1, with another library as the fallback, and no hand-written flow. CP3 found: `ClientOAuthProvider` is internal in that package. Public are only its options, `ITokenCache` and `TokenContainer`, and they take effect only inside the MCP client transport. Using it would mean opening an MCP session to the host for every sign-in and every renewal, against DEC-C02. The fallback was weighed and not taken: the client libraries that were considered are built for OpenID Connect sign-in with an ID token, know neither the protected-resource metadata of RFC 9728 nor the checks of REQ-C10, and would put a third-party dependency on the path of a secret in an open-source connector. What local Epic needs is small and fully specified by RFCs: one metadata chain, one authorization request with PKCE, one loopback answer, two calls to a token endpoint. It is written in `Epic.Infra.Hosted` (`SignIn/Discovery`, `SignIn/Flow`), about 500 lines, behind `IHostAccessTokens`, and every check of REQ-C10 has a test with a planted fault behind it. Local Epic validates no token: an access token is opaque to it, and the host validates it. Consequence: this code is security-sensitive and owned here. It can be replaced behind the same interface when a library fits. This reverses a statement of the proposal, so the owner confirms or overturns it. *Opinion.*
* **DEC-C04.** The MCP client starts the local host without a console and without a person watching it, so that process must not open a browser or wait for one. A command the person runs is explicit and can be repeated. As built, the command is not a program of its own: `Epic.Mcp.Host sign-in` and `Epic.Mcp.Host sign-out` are handled before anything is composed, serve no MCP client and end. Consequence: nothing is added to the installation, and the command always matches the installed version. It is not a tool, so a model cannot start a sign-in.
* **DEC-C05.** This is the first secret Epic stores itself. `docs/secure-pat.md` gives the present rule: tokens come from the operating system's credential store through a launcher, and Epic stores none. A refresh token cannot follow that rule, because it changes while Epic runs. Windows has a built-in protection for the current user. What to use on macOS and Linux without a new native dependency is Unknown. Consequence: connected mode is Windows-only until that is settled, and the command says so on other systems. As built: the file is encrypted with the data protection of the Windows account (DPAPI) through `System.Security.Cryptography.ProtectedData`, the one package of `Epic.Infra.Hosted`. Another account on the PC and a copy of the file elsewhere cannot read it. A program that runs as the same person can, as it can read everything else of that person. The host and the client ID are inside the protected content, and a sign-in is never returned for another host, so changing the configured address cannot send a token there.
* **DEC-C06.** `IndexSummaries` and `IndexDossiers` are constructed from store ports (`IndexSummaries.cs:8`, `IndexDossiers.cs:11`). Giving those ports refusing implementations in connected mode needs no change to the classes or the tools, and guarantees that nothing reads the local tables. The message comes back as a validation failure through the existing classification. The alternative, hiding the tools in connected mode, would make the tool list depend on a setting, and the view's calls to those tools would fail as unknown tools instead of with a message. *Opinion.*
* **DEC-C07.** A repeated read is harmless. A repeated create is not: the second attempt answers conflict and hides what happened. Uploads are safe to repeat, but the person decides, because the tool already tells them how. As built: a read is repeated once after a failed connection, a lost answer or status 502, 503 or 504. The one exception for writes is a 401: the request is sent once more with a renewed token, because a request refused with 401 was not carried out.
* **DEC-C08.** Options were a version segment in the path, a header, or none until a second version exists. With one host and one connector, a marker would describe nothing. The contract is made tolerant instead: local Epic ignores a member it does not know, so a host can add members without a new version. A change that removes or renames a member needs a marker, and adding one then is itself an additive change (a new path prefix). *Opinion.*
* **DEC-C09.** The Workspace module stays local in this design. Connecting it is a design of its own.
* **DEC-C10.** RFC 8252 recommends the loopback IP literal over the name `localhost`, which can resolve to something else. The listener binds 127.0.0.1 only, on a port that is free at that moment. Consequence: the operator registers `http://127.0.0.1/callback`, and the authorization server must ignore the port of a loopback redirect, as RFC 8252 asks. Whether the first authorization server does is seen in CP4.
* **DEC-C11.** RFC 8707 lets a client name the resource a token is for. Metadata has no way to say whether an authorization server accepts the parameter, and at least one widely used server refuses a request that carries it. A sign-in that works with one server and fails with another for a parameter that the person cannot change is worse than leaving it out. Consequence: the scopes in the host's metadata decide the audience, and a host that names scopes of another API would receive a token for that API. The person chooses the host and sees the consent page of the authorization server; the host is trusted to that extent. Revisit when the first host's authorization server is known. *Opinion.*
* **DEC-C12.** A sign-in is renewed without the person only with a refresh token, and an authorization server that follows OpenID Connect issues one only when the request holds the scope `offline_access`. Found by running the sign-in against a host: a host names the scopes of its own API, so a request with only those scopes is answered without a refresh token, and the person would sign in again each time the access token ends. Two parties could add the scope. The host could list it in its metadata, but then every client that reads that metadata asks for it, and the scope says nothing about the resource. Local Epic adds it instead, and only when the metadata of the authorization server lists it in `scopes_supported`, compared exactly: a server that does not offer the scope may refuse a request that holds it. It is added once, after the scopes of the host, and never alone: a host that names no scope leaves the scope to the authorization server. Consequence: the consent page of the authorization server may show one more permission, to keep access without the person present. A server that issues refresh tokens without the scope, or lists no scopes, is unaffected. *Opinion.*
* **DEC-C13.** Five questions, each with the proposal and the alternative that was weighed. The owner accepted the five proposals on 2026-12-13.
  1. *The size of a page.* Proposed: bytes, asked for by local Epic in every request (`maxBytes`, 4 MiB). The limit that must hold is in bytes, `IndexApi.MaximumAnswerBytes`, and local Epic is the side that knows it, so no number is shared between the two sides. An ordinary list stays one request. Alternative: a number of entries (`limit`). It is the simpler cut for a host, but it is safe only together with the length bounds of an entry, which makes three numbers in two components that must fit. At a number that is safe for the longest entries, about 500, an index of 3,000 ordinary documents takes six requests where it takes one today.
  2. *Cursor or offset.* Proposed: a cursor that names the last entry sent. An entry that is created while local Epic reads cannot shift the pages. Alternative: an offset. It is simpler, and every creation before the offset makes one entry appear twice.
  3. *How local Epic assembles a list.* Proposed: below the application interface, in `RemoteIndexCatalogs`, so the tools and their results do not change (REQ-C02). Alternative: pages up to the tools. That changes two tool contracts in both modes and is a change of its own.
  4. *An older side.* Proposed: `maxBytes` is required, and a request without it is refused with a message. Alternative: answer such a request with the whole list, as today. That keeps an older local Epic working, and it keeps the answer without a bound on the host for anyone who leaves the parameter out. Not weighed further: answering it with the first page, because an older local Epic would show a shortened list and not say so.
  5. *The end of a list.* Proposed: a bound of 100 MiB on the pages of one list together, and the two checks of a cursor. Without the bound, a host that keeps naming a `next` keeps local Epic reading until the call is cancelled, against REQ-C15. Alternative: no bound on the total, as standalone mode has none.

## 7. Implementation boundaries and acceptance

### 7.1 Phases

| Phase | Content | Needs a host | State |
| --- | --- | --- | --- |
| CP1 | Interfaces for the application operations; asynchronous writes; tools take the interfaces. No behaviour changes. | No | Built |
| CP2 | The HTTP contract and its fixtures; `Epic.Index.Data.Remote` against a stub; refusing store ports; the setting and the composition switch; `Epic.Infra.Hosted` with a token source that tests replace | No | Built |
| CP3 | The OAuth client, the token cache and the sign-in command, against a test authorization server | No | Built |
| CP4 | The scenarios against a real host | Yes | Proposed |
| CP5 | Paging of the two lists: the answer records, the function that cuts a page, the remote operations that join the pages, the fixtures. It does not wait for CP4. | No | Built |

CP4 starts from here: a host that serves the contract of chapter 4, a client registration at its authorization server, and the scenarios by hand. The points that only a real authorization server settles are DEC-C10, DEC-C11 and DEC-C12: whether it issues a refresh token for the request that local Epic makes.

CP1 can merge on its own. It is checked by the tests that exist.

### 7.2 Requirement to check

| Requirement | Source boundary | Phase | Check |
| --- | --- | --- | --- |
| REQ-C01 | `Epic.Index.Data.Remote` | CP2, CP4 | CHK-C01, local: the fixtures against a stub; external: SC-C02 by hand |
| REQ-C02 | `Epic.Modules.Index` | CP1, CP2 | CHK-C02, local: the stored payloads of the six tools replayed in both modes |
| REQ-C03 | `Epic.Mcp.Host`, `Epic.Modules.Index` | CP1 | CHK-C03, local: the existing default suite without the setting |
| REQ-C04 | `Epic.Index.Data.Remote` | CP2 | CHK-C04, local: a stub that refuses connections; the local Index tables are compared before and after |
| REQ-C05 | `Epic.Index.Data.Remote` | CP2 | CHK-C05, local: SC-C03 and SC-C04 against a stub |
| REQ-C06 | `Epic.Index.Data.Remote` | CP2 | CHK-C06, local: every Index tool outside the slice in connected mode; the local tables are compared before and after |
| REQ-C07 | `Epic.Mcp.Host` | CP2 | CHK-C07, local: SC-C01 |
| REQ-C08 | `Epic.Infra.Hosted` | CP2 | CHK-C08, local: SC-C08; the log and every tool result of a full run are searched for the test token |
| REQ-C09 | `Epic.Infra.Hosted` | CP3 | CHK-C09, local: the cache file does not contain the test token in clear text; the database and the environment are searched |
| REQ-C10 | Sign-in command | CP3 | CHK-C10, local: SC-C07 against a test authorization server, with a wrong state, a wrong issuer and a resource on another origin |
| REQ-C11 | `Epic.Infra.Hosted`, `Epic.Modules.Index` | CP3 | CHK-C11, local: SC-C06 |
| REQ-C12 | `tests` | CP2 | CHK-C12, local: the fixture set exists and the remote implementations pass it |
| REQ-C13 | `tests/Epic.Architecture.Tests` | CP2 | CHK-C13, local: new architecture tests for the two proposed projects |
| REQ-C14 | `Epic.Index.Data.Remote` | CP2 | CHK-C14, local: the requests a stub records are searched for the forbidden fields |
| REQ-C15 | `Epic.Index.Data.Remote` | CP2 | CHK-C15, local: SC-C09 |
| REQ-C16 | `Epic.Index.Data.Remote`, `Epic.Modules.Index` | CP5 | CHK-C16, local: SC-C10 against the reference host, with 800 indexes and 720 documents of the longest size, each list larger than one answer (`IndexApiLargeListTests`); the fixtures with two pages; every page of both lists at every size a caller can ask for, against the body as it is written (`IndexListPagesTests`); a host that does not end its list (`RemoteIndexPagingTests`) |

* A check marked local proves behaviour against a stub or a test server. It proves nothing about a real host or a real authorization server. Only CP4 does.
* Nothing is merged that changes the default suite's result without the setting.

## 8. References and sources

### 8.1 References

* Settings and permissions of local Epic: `docs/security-configuration.md`.
* The present rule for tokens: `docs/secure-pat.md`.
* The Index tools and their payloads: `src/Epic.Modules.Index`, `tests/Payloads`.

### 8.2 Sources

1. MCP C# SDK, `ModelContextProtocol.Core` 2.4.1, XML documentation in the package; read 2026-12-12. Supports: the types `ClientOAuthProvider`, `ClientOAuthOptions`, `ITokenCache` and their documented purpose. Which of them are public was read from the assembly in CP3: `ClientOAuthProvider` is internal.
2. RFC 9728, OAuth 2.0 Protected Resource Metadata; IETF. Supports: 4.3.
3. RFC 8252, OAuth 2.0 for Native Apps; IETF. Supports: the loopback redirect in REQ-C10.
4. RFC 7636, Proof Key for Code Exchange; IETF. Supports: PKCE in REQ-C10.
5. RFC 8414, OAuth 2.0 Authorization Server Metadata; IETF. Supports: where the metadata is read and the issuer check in 4.3.
6. RFC 9207, OAuth 2.0 Authorization Server Issuer Identification; IETF. Supports: the check of `iss` in 4.3.
7. RFC 8707, Resource Indicators for OAuth 2.0; IETF. Supports: DEC-C11.
8. OpenID Connect Core 1.0, section 11, Offline Access; OpenID Foundation. Supports: the scope `offline_access` in DEC-C12.
