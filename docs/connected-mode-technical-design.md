# Connected mode for Index: technical design

| | |
| --- | --- |
| Document | Technical design of connected mode: local Epic keeps Index data on a host and reaches it over HTTPS, next to the indexes it keeps on the PC. |
| Feature | Connected mode, first module: Index |
| Status | CP1, CP2, CP3, CP5, CP6 and CP7 are built and checked inside the tests: against a stub host, a reference host, a test authorization server and, for the view, a test host in a browser. CP4 is proposed. Nothing is checked against a real host or a real authorization server. CP8 and CP9 are proposed, with two open decisions (7.3). |
| Date | 2026-12-13 05:27 (UTC+01:00) |
| Scope | Included: six Index operations against a host, the HTTP contract a host must offer, sign-in from a PC, the settings, the local indexes beside the connected ones with a page for each in the Index view, the changes to existing projects. Excluded: the host itself, dossiers and summaries on a host, the Workspace, Reviews and Designer modules, a local copy with sync. |
| Code | `src/Epic.Index`, `src/Epic.Index.Data.Remote`, `src/Epic.Infra.Hosted`, `src/Epic.Modules.Index`, `src/Epic.Modules.Workspace`, `src/Epic.Mcp.Host`, `src/web-app/src/features/index`, `src/web-app/src/shell`, `tests/Contracts/index-api`, `tests/Epic.ContractTests/ConnectedMode`, `tests/Epic.UnitTests/Hosted`, `tests/Epic.UnitTests/IndexPaging`, `tests/Epic.UnitTests/IndexRemote`, `tests/Epic.Architecture.Tests`, `tests/Payloads` |
| Baseline | `main` at `c068629` (2026-12-11). .NET SDK 11.0.100, target `net11.0`, `ModelContextProtocol` 2.4.1. |

## 1. Purpose and executive summary

* Purpose: let several people work on the same Index data, by letting local Epic use a host as its Index store, without changing what the Index tools look like to Claude.

### 1.1 Executive summary

Local Epic today keeps everything in one SQLite file on one PC. Connected mode adds a second place for Index data: with a host address configured, the Index tools send their work to that host over HTTPS. The indexes in the SQLite file stay where they are, and a call reaches them only when it names the local storage. A write says where it goes: a connected installation refuses one that names no storage. The Index view shows the two as Connected indexes and Local indexes. Without the setting, Epic behaves as it does now, except for the length bounds of a new index, folder or upload (REQ-C23).

The cut sits just below the tools. The Index tools call two application classes, `IndexCatalogs` and `IndexDocuments`. This design puts an interface in front of each and adds a second implementation that calls the host. Tool names, inputs, outputs and failure kinds stay the same, because the remote implementation raises the same exceptions the local one raises.

The host is not part of this repository. This document specifies what a host must offer: an HTTP contract for six Index operations, and standard OAuth metadata so that local Epic can sign a person in without knowing who operates the host or which identity provider it uses.

The most important failure boundary is the token on the PC. It is the first secret that Epic itself would store. Until now Epic reads tokens from the environment and stores none (`docs/secure-pat.md`).

| Outcome | Mechanism | Guard |
| --- | --- | --- |
| Shared Index data from local Epic | Remote implementations of the Index application operations | No fallback to local Index data when the host is unreachable |
| The same tools in both modes | The cut is below the tools, and failures come back as the existing exceptions | The stored payloads under `tests/Payloads` are replayed in both modes |
| No change without the setting, except for the bounds of REQ-C23 | Composition adds the host at start only when the setting is there | The existing test suite passes unchanged |
| Shared and personal indexes side by side | Each Index tool takes the storage it works on | A call for one storage neither reads nor writes the other |
| Nothing is shared by accident | A write names its storage, and a write to the host needs an action and a budget of its own | A write without a storage is refused before anything is stored or sent |
| Sign-in that knows no provider | The host's metadata names the authorization server | The token is sent to the configured host only and is never logged or returned |

### 1.2 Core concepts and design status

* Vocabulary:
  * **Host**: a server that offers the contract in chapter 4. Its implementation is outside this repository.
  * **Standalone mode**: local Epic as at the baseline, with its own SQLite data.
  * **Connected mode**: local Epic with a host address configured.
  * **Storage**: where an index is kept. A connected installation has two: `connected`, the host, and `local`, the SQLite file on the PC. A standalone installation has only `local`.
  * **Connected index**, **local index**: an index of that storage. Nothing copies an index from one storage to the other.
  * **The slice**: the six Index operations in 4.1.
  * **Application operations**: the public methods of `IndexCatalogs` and `IndexDocuments`.
  * **Sign-in command**: a command the person runs once on the PC to sign in at the host's authorization server: `Epic.Mcp.Host sign-in`.
* Design status: CP1, CP2, CP3, CP5, CP6 and CP7 are built (7.1). CP4, CP8 and CP9 are proposed, and DEC-C17 and DEC-C18 are open (7.3). Statements about existing code were read at the baseline and carry a file reference.
* Contract authority: this document owns the requirements, the HTTP contract and the decisions of connected mode. The tool contracts are owned by the code in `src/Epic.Modules.Index`.
* Evidence qualification: **Built** exists at the baseline. **Proposed** is asked for here. **Unknown** has a gate that names when it must be settled.

## 2. Requirements and scenarios

### 2.1 Requirement inventory

| ID | Category | Observable requirement |
| --- | --- | --- |
| REQ-C01 | Functional | In connected mode a signed-in person lists indexes, lists sources, creates an index and a folder, uploads a document and reads it, all against the host. |
| REQ-C02 | Architecture | Names, inputs and outputs of the Index tools are the same in standalone and connected mode. One hint differs (REQ-C20). |
| REQ-C03 | Architecture | Without a host address, local Epic behaves as at the baseline, except for the bounds of REQ-C23. |
| REQ-C04 | Failure | When the host cannot be reached, an Index operation on a connected index reports that. It never answers from local Index data. |
| REQ-C05 | Failure | An upload repeated with the same upload ID and content returns the same receipt. A write whose answer is lost is reported as outcome unknown. |
| REQ-C06 | Architecture | For a connected index an Index operation outside the slice is refused with a clear message. Such a call neither reads nor writes local Index tables. |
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
| REQ-C17 | Functional | A connected installation offers its local indexes next to the connected ones. The catalog and every Index tool that names an index take a storage, `connected` or `local`. A read that names none reaches the host, and a write names its storage (REQ-C19). A call for one storage neither reads nor writes the other. |
| REQ-C18 | Functional | In a connected installation the Index view has two entries in its top navigation, Connected indexes and Local indexes, and each shows the indexes of that storage. Without a host the view has neither entry. |
| REQ-C19 | Security | In a connected installation a write of an Index tool names its storage. A write that names none is refused as invalid input with the two storages to pass, before anything is stored or asked of the host. A standalone installation has one storage, and its writes need none. |
| REQ-C20 | Functional | In a connected installation every Index tool that takes a storage declares that it reaches the open world. In a standalone installation no Index tool does. |
| REQ-C21 | Functional | The result of an Index tool that takes a storage names the storage that answered, in both modes, and the output schema of the tool declares that member. The two Index resources name it too. |
| REQ-C22 | Security | A write to the host needs the action `index.share` next to `index.write` and draws on a budget of its own: 20 writes at once, then one every 3 seconds. A refusal for either comes before the host is asked and says that nothing was stored. A write to the local storage needs neither. |
| REQ-C23 | Functional | In standalone and connected mode alike, a new index, folder or upload is refused when a value is over its bound: an index title of more than 200 characters or a description of more than 2,000, a folder name of more than 255, or upload metadata over the bounds its tool parameters state. An index, folder or document stored before these bounds stays readable and usable. Repeating an upload whose metadata is over a bound is refused. |
| REQ-C24 | Security | In connected mode a local Epic that serves the Index module does not start while `MCP_ALLOWED_WORKSPACES` is set, the empty value included: that limit names local workspaces and cannot narrow what the host serves. |
| REQ-C25 | Failure | Signing in or out waits for a renewal in progress, so the outcome the command prints is the one that stays. A renewal that has started runs to its end, also when the call that started it is cancelled, so a refresh token that the authorization server rotated is kept, unless writing it fails as well; one renewal holds the lock for less time than a waiter waits. A file failure while reading, writing or removing the kept sign-in is retried and then reported as a failure of the sign-in kept on this PC, or as a one-line command failure. It never crashes a command; a draft that holds tokens is removed, at the latest by the next sign-out. |

### 2.2 Scenario inventory

| ID | Trigger and precondition | Expected behaviour | Failure or boundary case | Requirements |
| --- | --- | --- | --- | --- |
| SC-C01 | Local Epic starts without a host address | Baseline behaviour, except for the bounds of REQ-C23 | A host address with `http:`: Epic does not start | REQ-C03, REQ-C07 |
| SC-C02 | A signed-in person uploads a document to the connected storage | A receipt with a document ID; nothing new in the local database | The host is stopped: unavailable; nothing is stored locally | REQ-C01, REQ-C04 |
| SC-C03 | The same upload is sent again | The same receipt, `Created` is false | The same upload ID with other content: conflict | REQ-C05 |
| SC-C04 | The connection drops after the host stored an upload | Outcome unknown; the repeat settles it | An index or folder creation with a lost answer: the repeat answers conflict, which tells the person it was stored | REQ-C05 |
| SC-C05 | A person asks for the dossier list of a connected index | Refused with "not available for connected indexes yet" | None | REQ-C06 |
| SC-C06 | A person who never signed in calls an Index tool | "Sign-in required" with the command | The refresh fails after the sign-in expired: the same answer | REQ-C11 |
| SC-C07 | The person runs the sign-in command | The browser opens at the authorization server from the host's metadata; the token cache is written | The metadata names a resource on another origin than the configured address: sign-in stops before the browser opens | REQ-C09, REQ-C10 |
| SC-C08 | The host answers a request with a redirect to another origin | The request fails as unavailable; the token is not sent again | The host answers 401 to a cached token: one silent refresh, then sign-in required | REQ-C08, REQ-C11 |
| SC-C09 | The host answers with a body above the limit or of the wrong shape | Unavailable, with a logged reason that contains no body text | None | REQ-C15 |
| SC-C10 | An index holds more documents of the longest size than fit in one answer, and a person lists its sources | Every document and folder is listed | The host keeps naming a next page: unavailable once the pages together pass the bound on their bytes or on their number, or at once when a cursor comes back | REQ-C15, REQ-C16 |
| SC-C11 | In a connected installation a call passes `storage: local` to create an index, upload a document and read it | The local database holds them. Nothing is asked of the host, and the catalog of the host does not list the index | An installation without a host gets `storage: connected`: refused as invalid input, with what to pass instead | REQ-C03, REQ-C17 |
| SC-C12 | A person opens Index in a connected installation and chooses Local indexes in the top navigation | The indexes of the PC are listed, and every address under that page keeps the storage | An installation without a host: neither entry is shown | REQ-C18 |
| SC-C13 | In a connected installation a call writes with an Index tool and names no storage | Refused as invalid input with the two storages to pass. Nothing is stored on the PC and nothing is asked of the host | The same call in a standalone installation: stored in the local database, as before | REQ-C03, REQ-C19 |
| SC-C14 | A person works with both sets of indexes and reads the catalog of each | Each result names the storage that answered, `connected` or `local` | A read that names no storage: `connected` in a connected installation, `local` in a standalone one | REQ-C17, REQ-C21 |
| SC-C15 | The allow-list of a PC leaves out `index.share`, and a call creates an index with `storage: connected` | Forbidden. Nothing is asked of the host. The same call with `storage: local` creates the index | The budget for writes to the host is spent: throttled, with the time to wait. A write to the local storage still works | REQ-C22 |
| SC-C16 | A client lists the tools of a connected installation | The fifteen Index tools that take a storage declare the open world. Names, inputs and outputs are those of a standalone installation | A standalone installation: no Index tool declares it | REQ-C02, REQ-C20 |
| SC-C17 | A person creates an index or a folder, or uploads a document, with a value over its bound, in either mode | Refused as a validation failure; nothing is stored | An index, folder or document stored before the bounds with a longer value: still listed, read and used. An upload with such metadata that is repeated with the same ID, through `index_upload` or `index_dossier_upload`: refused, where it used to get its first answer again | REQ-C23 |

## 3. System at a glance

### 3.1 Key processes

* *Local host (built).* `Epic.Mcp.Host` composes the modules and serves them over stdio. The MCP client starts it.
* *Index tools (built).* `IndexTools` in `Epic.Modules.Index` checks the action (`index.read` or `index.write`, and `index.share` for a write to the host), calls an application operation and maps failures through `IndexFailures.Classify`.
* *Index application operations (built).* `IndexCatalogs` and `IndexDocuments` in `Epic.Index` validate input and call the store ports.
* *SQLite Index store (built).* `Epic.Index.Data.Sql`.
* *Remote Index operations (built).* `Epic.Index.Data.Remote`: implementations of the application operations that call the host.
* *Storage selection (built).* `IndexStorages` in `Epic.Modules.Index` gives a tool the application operations of the storage that its call names.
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

In a connected installation both paths out of the tools exist. The storage of a call picks one (REQ-C17).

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
| `Epic.Index` (built, changed) | Index rules. Gains one interface per application class in the slice, the names of the storages and the record that holds the operations of one storage | None | As at the baseline |
| `Epic.Modules.Index` (built, changed) | Registers the local operations always and the remote ones when a host is configured. Gives each tool the operations of the storage that its call names. Three write tools become asynchronous | None | As at the baseline, plus `Epic.Index.Data.Remote` |
| `Epic.Modules.Workspace` (built, changed) | Tells the view at launch whether the installation is connected: `indexConnected` in the result of `epic_open` | None | As at the baseline |
| Index view in `src/web-app` (built, changed) | Shows Connected indexes and Local indexes in a connected installation, and sends the storage with every call of a local page | None | As at the baseline |
| `Epic.Index.Data.Remote` (built) | Calls the Index API and maps answers to the results and exceptions of `Epic.Index`. Refuses the operations outside the slice | None | `Epic.Index`, `Epic.Index.Domain`, `Epic.Infra.Hosted` |
| `Epic.Infra.Hosted` (built) | The validated host address, the one HTTP client, the sign-in (discovery, code flow, token endpoint), the kept sign-in and the access token it supplies | The kept sign-in | `HttpClient`; no project; one package, the data protection of the Windows account |
| Sign-in command (built) | `sign-in` and `sign-out` of the program `Epic.Mcp.Host`: reads the options, opens the browser, prints the outcome. The work is in `Epic.Infra.Hosted` | None | `Epic.Infra.Hosted`, `Epic.Modules.Index` for the path that starts the sign-in |
| `Epic.Index.Data.Sql` (built, unchanged) | Stores the local indexes, in standalone and in connected mode | The Index tables | As at the baseline |

* Reuse decision: the tools, the failure classification, the result records and the exceptions are reused as they are. Only the implementation behind the application operations is new.
* Trust boundaries:
  * Local Epic to the host: the host is the authority. It validates every request again and owns the values named in REQ-C14.
  * The host to local Epic: answers are untrusted input (REQ-C15).
  * The model to the token: the model never sees it. The token lives below the tools.
  * The model to the host: a model writes to the host only with a call that names the host (REQ-C19), and only while the installation allows the action and the budget lasts (REQ-C22). The rule checks the argument and not the intent. What a model passes on purpose is guarded by the approval that the client asks for the call, and the tool says there that it reaches outside the installation (REQ-C20).
* Existing rules that apply:
  * `LayeringTests.FeatureProjects_DoNotDependOnAdaptersOrOtherFeatureImplementations` and `IndexModuleTests.FeatureProject_DoesNotBuildTheFrontendOrReferenceTheMcpSdk` keep `Epic.Index` free of adapters and of the MCP SDK.
  * `LayeringTests.HttpClientAndPrimaryHandlers_BelongToProviderTransportFactories` scans every source file under `src` and allows an HTTP client only in the provider transport. A client for the host fails that test as it stands. The test now names one more factory, `HostTransport.CreatePrimaryHandler` in `Epic.Infra.Hosted`, the only other place that creates a client.
  * `LayeringTests.Host_ReferencesModuleEntryPointsRatherThanTheirAdapters` names `Epic.Infra.Hosted` beside the contracts, because the host project reads and validates the two settings.
  * New with CP2: `HostConnection_DependsOnNoOtherProjectOrPackage`, `RemoteIndexAdapter_ReachesNoLocalStorage` and `IndexApplication_HasNoHttpDependency` (REQ-C13).

### 3.5 Representative flow

Upload in connected mode (SC-C02):

1. Claude calls `index_upload` on local Epic with a new upload ID and `storage: connected`.
2. The tool checks `index.write`, and `index.share` because the call names the host. It calls the upload operation of that storage, the remote implementation.
3. The remote implementation asks the host connection for a client. The connection attaches the access token from the cache and refreshes it first when it is about to expire.
4. The host validates the token, applies its own rules and stores the document. It answers with the receipt.
5. The remote implementation validates the answer and returns the receipt. The tool returns the same result as in standalone mode, with `connected` as its storage.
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

* Compatibility baseline: the Index tool contracts at `c068629`, with the storage argument and its rules (REQ-C17, REQ-C19, REQ-C21, 4.6) and the bounds of REQ-C23 added in both modes (`docs/contributor-reference.md`, "Compatibility notes").
* Examples: the stored payloads under `tests/Payloads/index_catalog`, `index_sources`, `index_create`, `index_folder_create`, `index_upload` and `index_document_read`.

### 4.2 Index API

Settled in CP2. A host that offers connected mode implements these paths under its address. The fixtures in `tests/Contracts/index-api` are the authority for bodies and answers; their README states the format and how a host replays them. Every request names local Epic and the version of its build in `User-Agent`, as `Epic.Mcp.Host/<version>` (`HostUserAgent`). The header holds nothing about the person or the PC, so it adds no value that the host must own (REQ-C14). The version is the one the build stamped on the assembly. A stable release that is the promoted package of a beta therefore names the beta, where the MCP handshake names the installed release (`ServerIdentity`). A host may ignore the header.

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

A refused upload has two outcomes at the baseline: rejected before the upload began (a workspace that does not exist) and not committed (an index or a folder that does not exist, another upload with the same ID). The host states which one in `writeOutcome`, and local Epic passes that on. Local Epic does not derive the outcome from the status: a 404 or 409 of an upload is reported as not committed only when the answer states `NotCommitted`.

**Size of an entry of a list.** Local Epic reads at most `IndexApi.MaximumAnswerBytes` of an answer (REQ-C15), and a page of a list holds at least one entry (see "Paging of a list" below). So what one new entry adds to a list has a bound, wherever the application layer `Epic.Index` creates the entry (REQ-C23):

* A new index: a title of at most 200 and a description of at most 2,000 characters (`KnowledgeIndex.Create`).
* A new folder: a name of at most 255 (`Folder`).
* A new upload, also a source that is uploaded to a dossier, because it is listed with the sources of its index: a filename of at most 255, a title of at most 200 when one is sent, and a description of at most 2,000 (`MarkdownDocument.Admit`).

A longer value is refused as a validation failure, in standalone mode as in connected mode. The lengths count UTF-16 code units, as the bound of a summary does. What was stored earlier is still read and used. The description of each of these tool parameters states its bound, as "at most 200 characters", the form the Designer and Workspace tools use: `title` and `description` of `index_create`, `name` of `index_folder_create`, `fileName`, `title` and `description` of `index_upload`, and `fileName` and `title` of `index_dossier_upload`. For the connected storage local Epic sends the values on unchecked, so there REQ-C23 rests on the host, which refuses them when it runs this application layer; no fixture holds a host to that.

Limits of this slice:

* The number of entries has no bound: indexes over all workspaces in OP-C01, and documents and folders of an index in OP-C02. With entries of the longest size, about 700 documents or about 790 indexes fill an answer when their text is outside ASCII, and about 4,000 and 4,500 when it is ASCII. That is why both lists are answered in pages, as described below. Against a host that does not page, a list above the limit is reported as unavailable.
* A repeat of an upload that was stored before the bounds with a longer value is refused as a validation failure, where it used to get its first answer again. This holds for `index_upload` and for `index_dossier_upload`. Both admit the metadata before the store looks for the committed upload, which departs from the rule of the store port to look for a committed repeat before mutable admission rules (`IIndexDocumentStore`). Keeping such a repeat working would need the check inside the transaction of the store.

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
* An address that is not an HTTPS origin, a missing client ID, or, when the Index module is served, an `MCP_ALLOWED_WORKSPACES` that is set, also to the empty value (REQ-C24, 5.1), stops the start with `MOD003`. The message names the setting and the problem and does not repeat the value.
* They are documented in `docs/security-configuration.md`.
* No setting holds a token.
* The person signs in with `Epic.Mcp.Host sign-in --host <address> --client-id <client ID>` and out with `Epic.Mcp.Host sign-out` and the same options. An option that is left out is read from the setting of the same meaning. When a tool reports that sign-in is required, its message holds the complete command line. The installers do not put the program on the `PATH`, so the line names the program by the path of the running program:
  * that path, unquoted, when it holds no whitespace and no shell metacharacter;
  * otherwise the PowerShell form `& '<path>' sign-in …`;
  * from a development build started with `dotnet`, `dotnet <path of Epic.Mcp.Host.dll> sign-in …`, with the path in the PowerShell form `'<path>'` when it holds whitespace or a shell metacharacter.

  As installed, the path lies in the profile folder of the person, which usually carries the name of the Windows account, and the message reaches the model's context with it.

### 4.5 Changes to existing code

* `Epic.Index`: one interface for the four operations of `IndexCatalogs` in the slice and one for the two of `IndexDocuments`. `CreateIndex`, `CreateFolder` and `Upload` are synchronous at the baseline (`IndexCatalogs.cs:30`, `IndexCatalogs.cs:40`, `IndexDocuments.cs:23`) and become asynchronous on the interfaces, because a remote call must not block.
* `Epic.Modules.Index`:
  * `IndexTools` and `IndexReads` take the interfaces where they take the concrete classes at the baseline (`IndexTools.cs:27`, `IndexReads.cs:10`).
  * The tool methods `Create`, `CreateFolder` and `Upload` return a task (`IndexTools.cs:134`, `148`, `176`). The wire contract does not change.
  * `IndexModule.ConfigureServices` registers the SQLite-backed operations in every installation, and the remote operations under a key when a host is configured. `IndexModule.InitializeAsync` checks the SQLite schema in every installation. Until CP6 a connected installation registered and checked nothing of SQLite.
  * `IndexTools` and `IndexReads` take `IndexStorages` where they took the interfaces, and ask it inside the envelope of the tool for the operations of the storage that the call names (4.6).
* The classes outside the slice, `IndexSummaries` and `IndexDossiers`, keep their constructors. For the connected storage their store ports get implementations that refuse every call with the message of SC-C05 (DEC-C06).
* The SQLite-backed operations stay synchronous inside and return completed tasks.
* No tool is added, removed or renamed. No tool changes its visibility. Fifteen tools gain one optional argument, `storage`, in both modes (4.6).
* With CP7 the result of those fifteen tools gains the member `storage`, in both modes, and the Index module declares a third action, `index.share`. `RateLimitedAuthorization` in the host project holds a second small budget next to the one for publishing (4.6).
* `Epic.Modules.Workspace`: every launch result of `epic_open` gains the member `indexConnected`. The host project passes the fact to the module as it passes the enabled views (`ModuleCatalog.cs`). It is not a capability: nothing can allow or deny it.
* `Epic.Mcp` and `Epic.Mcp.Hosting`: `WithToolBoundary` and `AddEpicServer` have a second form for a host that serves several people, which takes a function that describes the cause of a failure. The message of a failure is written for the caller and may repeat what the caller sent, and so may the text of its cause. With the second form the boundary logs every failed tool call itself and without such text: a classified failure with its code and kind (event 3103), any other failure as unclassified (event 3104), each with the described cause and with neither a message nor an exception. The scope of a call then names the tool only when it is registered and the request ID only when it is a number. A failure that no tool classified is handed to the SDK as one that holds only the description; a failure of the protocol is handed on as it is, because the SDK gives its message to the client. What the boundary does not control: the SDK logs for itself, at warnings and errors, a call of a tool that does not exist with the name the client sent, the message of a failure of the protocol, and a resource that cannot be read with its address. A host that must keep those out of its log turns the log categories of the SDK off, and loses no failed tool call by that. Local Epic keeps the first form and event 3101, where the person who reads the log is the person who sent the text.

### 4.6 Two storages in one installation

Built in CP6 (REQ-C17, REQ-C18, DEC-C14). The rule for a write, the hint, the storage in a result and the action for a write to the host are built in CP7 (REQ-C19 to REQ-C22, DEC-C15, DEC-C16).

**The argument.** `storage` is optional and takes `connected` or `local`. For a read, left out or null means the installation's own storage: the host when one is configured, the SQLite file otherwise. So a read from before CP6 means what it meant. For a write that holds in a standalone installation only. A connected installation refuses a write that names no storage (see "A write" below).

| Tools | Storage |
| --- | --- |
| `index_catalog`, `index_sources`, `index_create`, `index_folder_create`, `index_upload`, `index_document_read` | The one the call names. Both storages serve them |
| `index_document_summary_request` and the eight dossier tools | The one the call names. The connected storage refuses them (SC-C05) |
| `index_document_summary_read`, `index_document_summary_status`, `index_document_summary_save` | No argument. They take a request ID and no index, and only the local storage issues a request |
| The two resources of a document and of a dossier | No argument: an address names no storage, so they read the installation's own |

* An installation without a host refuses `connected` as a validation failure that says to leave the argument out or to pass `local`. The enum is the same in both modes, so the tool contract does not depend on a setting (REQ-C02).
* The storage is chosen inside the envelope of the tool, so the refusal is classified like every other one.
* The local storage needs no host and no sign-in: a call for it works while the host is down or nobody is signed in.
* The server instructions of a connected installation tell a model that it has two sets of indexes, that a read reaches the connected ones unless it passes `local`, that every result names the storage that answered, that a write must pass a storage, and that it writes to the host only what the person wants to share there. They also say that summaries and dossiers exist for local indexes only.

**A write.** Six of the fifteen tools write: `index_create`, `index_folder_create`, `index_upload`, `index_document_summary_request`, `index_dossier_upload` and `index_dossier_save`.

| Installation | A write that names no storage | A write that names `connected` | A write that names `local` |
| --- | --- | --- | --- |
| Standalone | Stored in the local database | Refused: no host is configured | Stored in the local database |
| Connected | Refused: the write must say where it goes | Needs `index.share` and draws on the budget for writes to the host | Stored in the local database |

* The refusal is a validation failure with the write outcome Rejected. It names the two storages and says that nothing was stored (`IndexStorages.OfWrite`). The rule is checked inside the envelope of the tool and before the storage is chosen, so the three writes that the host does not serve (SC-C05) get this refusal too when they name no storage.
* The schema keeps the argument optional in both modes (REQ-C02). The description of the argument says that a connected installation refuses a write without it.
* A write to the host demands `index.share` after `index.write` (`IndexTools.Admit`). The module declares the action in every installation, so an allow-list may name it before a host is configured. A PC whose allow-list leaves it out writes to its local indexes only and still reads the host.
* The budget belongs to the action, as the budget for publishing belongs to `reviews.publish` (`RateLimitedAuthorization.SharingActions`): 20 writes at once, then one every 3 seconds. A refusal is reported as throttled, with the time to wait and the write outcome Rejected.

**The result.** The structured content of the fifteen tools ends with the member `storage`: the storage that answered, `connected` or `local`. The text block holds the same JSON, and the output schema declares the member as required (`StorageNamedResult`). A standalone installation says `local`. The two resources name it as the read tools do. The three tools that take a request ID name none.

**The hint.** In a connected installation the fifteen tools declare the open world (`IndexToolSurface`, DEC-C16). The hint belongs to the tool and not to the call, so it also holds for a call that passes `local`. The three tools that take a request ID reach the local database only and keep the hint of a standalone installation.

**The view.** `epic_open` says in `indexConnected` whether a host is configured. The web app treats it as it treats `reviewsAvailable`: a feature of the Index view that is enabled only then. A launch result without the member, from an older server, is read as not connected.

| Address | Page |
| --- | --- |
| `#/index` and the addresses under it, as before | The installation's own storage. In a connected installation the entry Connected indexes points here |
| `#/index/local`, `#/index/local/{workspaceId}/{shortKey}`, `…/sources`, `…/sources/{documentId}` | The local storage of a connected installation, behind the entry Local indexes |

* A local page sends `storage: local` with every call except the status of a summary request. In a connected installation the pages of the installation's own storage send `storage: connected` in the same way, so their writes pass the rule of REQ-C19. In a standalone installation those pages send no storage, so that view sends what it sent before.
* The local addresses are resolved first. No workspace has the ID `local`, so such an address never names a connected index, also when a local index has the key `sources`.
* Each storage has its own workspaces, selection and drafts in the view. Going from one entry to the other starts the Index page again, after the shell has asked about an unsaved draft, as it does on every page change.
* On the Connected indexes page the workspace selected on the PC is followed only when the host has a workspace with that ID. Otherwise the page starts at the first workspace of the host. The Local indexes page follows the selection of the PC, as the Index view of a standalone installation does.
* What the view tells a model about an open index, document or dossier names the storage on every page of a connected installation, so a tool call for "this index" reaches the index on screen.
* An installation without a host that is given a local address says to connect Epic to a host. Its own addresses show its local indexes, as before.

Limits of CP6:

* Nothing copies or moves an index between the storages.
* The Local indexes page needs a local workspace before an index can be created, as standalone mode does. The workspaces of the two storages are still not connected (DEC-C09).
* A summary request made from a local page is saved through the tools that take no storage. That is correct only because the connected storage issues no request. The day a host offers summaries, those three tools need the argument too.

Limits of CP7:

* The rule for a write checks that a storage is named. It cannot check that the person wanted it. A model that passes `connected` writes to the host, within the action, the budget and the approval of the client.
* An allow-list written before CP7 that names `index.write` and not `index.share` stops every write to the host until the action is added. Reads are not affected. `docs/security-configuration.md` says so.
* The budget counts the writes of one local Epic. A host keeps its own limits for a person who runs several.
* A hint is advice to a client, which must not trust it unless it trusts the server (source 11). It guards nothing by itself.

## 5. State and failure

### 5.1 State and lifecycle

| State | Owner | Lifetime |
| --- | --- | --- |
| Index data in connected mode | The host | The host's concern |
| Local Index tables | Local Epic's SQLite file | In connected mode read and written only by a call that names the local storage. A call without a storage does not touch them. Without the setting they are the only storage. |
| Kept sign-in (token cache) | `Epic.Infra.Hosted`, in the local application data of the person: one file per host and client ID, encrypted for the Windows account | Written by `sign-in`. Renewed by every running local Epic of that person, one at a time. Removed by `sign-out`, together with drafts of the same file that a failed write left, and when the authorization server refuses the refresh token. Each write and removal holds the lock of the kept sign-in (5.2, REQ-C25). |
| Access token in memory | The local host process | For one request. The kept sign-in is read again for the next one, so a sign-in or a renewal by another process is used at once. |

* Connected local Epic keeps no copy of a connected index.
* Switching modes moves no data. A document uploaded in standalone mode is not on the host, and the reverse. After the setting is added, the indexes from standalone mode are the local indexes.
* Workspaces are not connected. `index_catalog` returns the host's workspaces, or the local ones when it is called with `storage: local`, and `workspace_catalog` keeps returning the local ones. An Index operation works for a workspace ID that the host knows. This is a known limit of the first module and is visible to the person (DEC-C09).
* In connected mode a local Epic that serves the Index module does not start while `MCP_ALLOWED_WORKSPACES` is set, the empty value included (MOD003). Only the Index module reaches the host, so a server without it starts with the limit. That limit names local workspaces and cannot narrow what the host serves; refusing the start keeps calls to the connected storage from ignoring it without a word (REQ-C24). Calls with `storage: local` would honour the limit, so the refusal also withholds the local indexes and the other modules of that server. The check is part of the start of the server; the sign-in command does not make it.

### 5.2 Failure behaviour

| Failure | Behaviour |
| --- | --- |
| Host unreachable when local Epic starts | Local Epic starts. Index operations report unavailable when called. |
| Host unreachable during a read | Unavailable. No local data is returned. |
| Host unreachable or nobody signed in, and the call names the local storage | The call works. The local storage asks nothing of the host. |
| A call names the connected storage in an installation without a host | Validation failure that says to leave the storage out or to pass `local`. Nothing is read. |
| A write names no storage in a connected installation | Validation failure that says to pass `connected` or `local`. Nothing is stored and nothing is asked of the host. |
| A write names the host and the allow-list leaves out `index.share` | Forbidden, as every action that the allow-list leaves out. Nothing is asked of the host. |
| A write names the host and the budget for such writes is spent | Throttled, with the time to wait. Nothing is asked of the host. |
| No answer to a write | Outcome unknown. The person repeats an upload with the same upload ID. |
| Token cache missing, damaged, not decryptable for this account, or expired without a refresh | Sign-in required, with the command to run. A file that another program holds is not a missing sign-in (see below). |
| 401 with a token from the cache | One silent refresh and one repeat of the request, also for a write, because a request refused with 401 was not carried out. Then sign-in required. |
| 403 | Not authorized. The message says that the host refused, so the person does not look at local permissions. |
| The token cache cannot be protected on this operating system | The sign-in command refuses before it opens a browser and says so. |
| The authorization server cannot renew the sign-in now (unreachable, or an answer that is neither tokens nor a refusal) | Unavailable. Nothing was sent to the host, so a write stored nothing. The kept sign-in stays. |
| The authorization server refuses the refresh token | The kept sign-in is removed. Sign-in required. |
| Two local Epics of one person renew at the same time | One renews. The other waits for it and uses the result, because a refresh token is often valid once. |
| The person signs in or out while a renewal is in progress | The command waits for the renewal: sign-in and sign-out take the lock of the kept sign-in around writing or removing it, as a renewal does, so the outcome the command prints is the one that stays (REQ-C25). Sign-in takes the lock only after the authorization code is redeemed, so no renewal waits for the browser. A renewal holds the lock for at most its 15 seconds at the authorization server and the file work around them, less than the 20 seconds that a waiter waits, so the command gets the lock after one renewal. Several renewals that queue while the authorization server does not answer can outlast that wait; the command then fails in one line and can be run again. A stop (Ctrl+C) ends only the wait for the lock: a stopped sign-out says the sign-in was not removed. |
| The file of the kept sign-in cannot be read, written or removed at this moment, for example because another process has it open | The store tries again for about half a second and removes the draft of a write that failed. A failure that remains is reported by a tool as unavailable, with a message that names the sign-in kept on this PC and not the host, and by the sign-in and sign-out commands as a failure of one line with exit code 1. The kept sign-in stays as it was. No command crashes. A draft whose removal fails as well stays until the next sign-out removes it (REQ-C25). |
| A tool call is cancelled while a renewal is at the authorization server | The call stops waiting. The renewal goes on, keeps the tokens the server answered with and frees the lock, because a server that rotates refresh tokens has spent the old one (REQ-C25). When writing the renewed tokens fails, they are lost and the next call asks for a sign-in. |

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
| DEC-C14 | How a connected installation offers its local indexes | The owner asked on 2026-12-13 for both in one view, as Connected indexes and Local indexes. Built in CP6 with a storage argument on the tools. The mechanism is to be confirmed by the owner. | Confirm |
| DEC-C15 | Whether a write that names no storage reaches the host | Decided by the owner on 2026-12-13, as proposed: a connected installation refuses such a write and says which storages to pass. A read keeps the default. Built in CP7. | Resolved |
| DEC-C16 | Whether the hints of a tool may differ between standalone and connected mode | Decided by the owner on 2026-12-13, as proposed: the hints may differ. Names, inputs and outputs stay the same. Built in CP7. | Resolved |
| DEC-C17 | Whether a person can sign in through the MCP client | Open. Reopens DEC-C04. Proposed on 2026-12-13: yes, where the client can show a sign-in page, with the command as the fallback. | Before CP9 |
| DEC-C18 | Whether a host states what it offers before connected mode is released | Open. Revisits DEC-C08. Proposed on 2026-12-13: yes, in one answer that local Epic reads. | Before CP8 |

Rationale and consequences:

* **DEC-C01.** The store ports take domain objects and a fingerprint that the caller computed. A host cannot trust either from a client. The application operations take plain input and return plain records, so a host can run every rule itself.
* **DEC-C02.** The alternative is to let local Epic call the host's MCP tools. That would reuse the SDK's sign-in directly, but tool results are shaped for a model: text cut into parts and wrapped in an envelope. Mapping them back to records would put a second parser in the connector. Consequence: the host offers two surfaces, and sign-in needs DEC-C03.
* **DEC-C03.** The proposal was the generic client in `ModelContextProtocol.Core` 2.4.1, with another library as the fallback, and no hand-written flow. CP3 found: `ClientOAuthProvider` is internal in that package. Public are only its options, `ITokenCache` and `TokenContainer`, and they take effect only inside the MCP client transport. Using it would mean opening an MCP session to the host for every sign-in and every renewal, against DEC-C02. The fallback was weighed and not taken: the client libraries that were considered are built for OpenID Connect sign-in with an ID token, know neither the protected-resource metadata of RFC 9728 nor the checks of REQ-C10, and would put a third-party dependency on the path of a secret in an open-source connector. What local Epic needs is small and fully specified by RFCs: one metadata chain, one authorization request with PKCE, one loopback answer, two calls to a token endpoint. It is written in `Epic.Infra.Hosted` (`SignIn/Discovery`, `SignIn/Flow`), about 500 lines, behind `IHostAccessTokens`, and every check of REQ-C10 has a test with a planted fault behind it. Local Epic validates no token: an access token is opaque to it, and the host validates it. Consequence: this code is security-sensitive and owned here. It can be replaced behind the same interface when a library fits. This reverses a statement of the proposal, so the owner confirms or overturns it. *Opinion.*
* **DEC-C04.** The MCP client starts the local host without a console and without a person watching it, so that process must not open a browser or wait for one. A command the person runs is explicit and can be repeated. As built, the command is not a program of its own: `Epic.Mcp.Host sign-in` and `Epic.Mcp.Host sign-out` are handled before anything is composed, serve no MCP client and end. Consequence: nothing is added to the installation, and the command always matches the installed version. It is not a tool, so a model cannot start a sign-in.
* **DEC-C05.** This is the first secret Epic stores itself. `docs/secure-pat.md` gives the present rule: tokens come from the operating system's credential store through a launcher, and Epic stores none. A refresh token cannot follow that rule, because it changes while Epic runs. Windows has a built-in protection for the current user. What to use on macOS and Linux without a new native dependency is Unknown. Consequence: connected mode is Windows-only until that is settled, and the command says so on other systems. As built: the file is encrypted with the data protection of the Windows account (DPAPI) through `System.Security.Cryptography.ProtectedData`, the one package of `Epic.Infra.Hosted`. Another account on the PC and a copy of the file elsewhere cannot read it. A program that runs as the same person can, as it can read everything else of that person. The host and the client ID are inside the protected content, and a sign-in is never returned for another host, so changing the configured address cannot send a token there.
* **DEC-C06.** `IndexSummaries` and `IndexDossiers` are constructed from store ports (`IndexSummaries.cs:8`, `IndexDossiers.cs:11`). Giving those ports refusing implementations for the connected storage needs no change to the classes or the tools, and guarantees that such a call reads no local table. The message comes back as a validation failure through the existing classification. The alternative, hiding the tools in connected mode, would make the tool list depend on a setting, and the view's calls to those tools would fail as unknown tools instead of with a message. *Opinion.*
* **DEC-C07.** A repeated read is harmless. A repeated create is not: the second attempt answers conflict and hides what happened. Uploads are safe to repeat, but the person decides, because the tool already tells them how. As built: a read is repeated once after a failed connection, a lost answer or status 502, 503 or 504. The one exception for writes is a 401: the request is sent once more with a renewed token, because a request refused with 401 was not carried out.
* **DEC-C08.** Options were a version segment in the path, a header, or none until a second version exists. With one host and one connector, a marker would describe nothing. The contract is made tolerant instead: local Epic ignores a member it does not know, so a host can add members without a new version. A change that removes or renames a member needs a marker, and adding one then is itself an additive change (a new path prefix). *Opinion.*
* **DEC-C09.** The Workspace module stays local in this design. Connecting it is a design of its own. Until then the operator's limit of workspaces cannot apply to the host, so a connected local Epic that serves the Index module does not start while it is set (5.1, REQ-C24). The narrower option, to refuse only calls with `storage: connected` while the limit is set and keep the local indexes, was weighed and left for when workspaces line up (step 7 of 7.3): a server that starts while a limit cannot apply is easier to misread than one that does not start.
* **DEC-C10.** RFC 8252 recommends the loopback IP literal over the name `localhost`, which can resolve to something else. The listener binds 127.0.0.1 only, on a port that is free at that moment. Consequence: the operator registers `http://127.0.0.1/callback`, and the authorization server must ignore the port of a loopback redirect, as RFC 8252 asks. Whether the first authorization server does is seen in CP4.
* **DEC-C11.** RFC 8707 lets a client name the resource a token is for. Metadata has no way to say whether an authorization server accepts the parameter, and at least one widely used server refuses a request that carries it. A sign-in that works with one server and fails with another for a parameter that the person cannot change is worse than leaving it out. Consequence: the scopes in the host's metadata decide the audience, and a host that names scopes of another API would receive a token for that API. The person chooses the host and sees the consent page of the authorization server; the host is trusted to that extent. Revisit when the first host's authorization server is known. *Opinion.*
* **DEC-C12.** A sign-in is renewed without the person only with a refresh token. OpenID Connect Core 1.0, section 11, defines the scope `offline_access` to ask for one, so an authorization server that follows it can be expected to issue a refresh token only when the request holds that scope. A host names the scopes of its own API, so a request with only those scopes would be answered without a refresh token, and the person would sign in again each time the access token ends. This is reasoned from the specification and not yet seen with a real authorization server; CP4 confirms it (7.1). Two parties could add the scope. The host could list it in its metadata, but then every client that reads that metadata asks for it, and the scope says nothing about the resource. Local Epic adds it instead, and only when the metadata of the authorization server lists it in `scopes_supported`, compared exactly: a server that does not offer the scope may refuse a request that holds it. It is added once, after the scopes of the host, and never alone: a host that names no scope leaves the scope to the authorization server. Consequence: the consent page of the authorization server may show one more permission, to keep access without the person present. A server that issues refresh tokens without the scope, or lists no scopes, is unaffected. *Opinion.*
* **DEC-C13.** Five questions, each with the proposal and the alternative that was weighed. The owner accepted the five proposals on 2026-12-13.
  1. *The size of a page.* Proposed: bytes, asked for by local Epic in every request (`maxBytes`, 4 MiB). The limit that must hold is in bytes, `IndexApi.MaximumAnswerBytes`, and local Epic is the side that knows it, so no number is shared between the two sides. An ordinary list stays one request. Alternative: a number of entries (`limit`). It is the simpler cut for a host, but it is safe only together with the length bounds of an entry, which makes three numbers in two components that must fit. At a number that is safe for the longest entries, about 500, an index of 3,000 ordinary documents takes six requests where it takes one today.
  2. *Cursor or offset.* Proposed: a cursor that names the last entry sent. An entry that is created while local Epic reads cannot shift the pages. Alternative: an offset. It is simpler, and every creation before the offset makes one entry appear twice.
  3. *How local Epic assembles a list.* Proposed: below the application interface, in `RemoteIndexCatalogs`, so the tools and their results do not change (REQ-C02). Alternative: pages up to the tools. That changes two tool contracts in both modes and is a change of its own.
  4. *An older side.* Proposed: `maxBytes` is required, and a request without it is refused with a message. Alternative: answer such a request with the whole list, as today. That keeps an older local Epic working, and it keeps the answer without a bound on the host for anyone who leaves the parameter out. Not weighed further: answering it with the first page, because an older local Epic would show a shortened list and not say so.
  5. *The end of a list.* Proposed: a bound of 100 MiB on the pages of one list together, and the two checks of a cursor. Without the bound, a host that keeps naming a `next` keeps local Epic reading until the call is cancelled, against REQ-C15. Alternative: no bound on the total, as standalone mode has none.
* **DEC-C14.** The owner asked for two entries in the Index view: Connected indexes, and Local indexes for the person's own indexes that no host shares. A view can only call tools, so the choice had to reach the tools. Three ways were weighed.
  1. *A second registration of Epic without the setting.* Nothing to build. The two sets never meet in one view, and the person switches servers where they wanted to switch pages.
  2. *A switch that the installation remembers.* One call then changes what every later call means, also for a model that did not make the switch.
  3. *An argument on each call.* Built: `storage`, optional, with the host as the default of a connected installation. A call says where it works, nothing is remembered, and a call without the argument behaves as before.

  Consequences: fifteen tools gain an argument, in both modes, so REQ-C02 still holds. The module registers the SQLite store in connected mode too. CP2 had left it out, and that absence was the proof of REQ-C06. The proof is now a test of the call (CHK-C06). *Opinion.*
* **DEC-C15.** Until CP7 a call that named no storage got the host, a read and a write alike (DEC-C14). The trust boundaries of 3.4 named the host, its answers and the token. They did not name the model as a writer. A model that has read a file on the PC can pass it to `index_upload`, and without a storage the document goes to everyone who shares the host. Nobody chose that for this document. Three ways were weighed.
  1. *Keep the default.* Nothing to build. The only guard is the approval that a client asks for a tool call, and the tool says there that it reaches nothing outside the installation (DEC-C16).
  2. *A write names its storage.* Chosen. A connected installation refuses a write without a storage as a validation failure that says to pass `connected` or `local`, as an installation without a host refuses `connected` today (4.6). That holds for `index_create`, `index_folder_create` and `index_upload`, which the host serves. It also holds for the summary request and the two dossier writes, which the host refuses today (SC-C05): their refusal then names `local`, which works. A read keeps the default. The schema stays the same in both modes (REQ-C02).
  3. *Ask the person.* A write to the host asks through the client, as `workspace_context_link` does (`PersonConfirmation`). It is the strongest guard, and it stops every upload of a batch, also the ones the person asked for.

  Consequences: REQ-C17 changed, and REQ-C19 holds the rule. A read that names no storage reaches the host, and a write that names none is refused. In a connected installation the pages of the installation's own storage send `storage: connected` with every call, where they sent none before (4.6). They send it with their reads too, so one page does not follow two rules. A standalone installation is not affected, because it has one storage. A model that leaves the storage out learns the rule from the refusal, and nothing was stored. *Opinion.*
* **DEC-C16.** Until CP7 every Index tool declared that it reaches nothing outside the installation (`OpenWorld = false`, read from the tool list of a connected installation on 2026-12-13). In a connected installation that was not true: `index_upload` sends a document to a host that other people read, and a read returns text that other people wrote. The hint says whether a tool may reach an open world of external entities, and a tool that declares nothing counts as open (source 11). REQ-C02 names the names, inputs and outputs of the tools, and not their hints. DEC-C06 kept the list of tools independent of the setting, because the calls of the view would otherwise fail as unknown tools. A hint that differs breaks no call. Three ways were weighed: false in both modes, as it was, which is wrong when connected; true in both modes, which is wrong for a standalone installation, whose Index tools reach nothing outside the PC; and one value per mode. Chosen: the Index tools that take a storage declare the open world in a connected installation (REQ-C20). The hint belongs to the tool and not to the call, so it also holds for a call that passes `local`. Consequence: a hint is advice. A client must treat it as untrusted unless it trusts the server (source 11), so it guards nothing by itself. The guards are DEC-C15 and the action and budget of REQ-C22. `docs/designer-mcp-research-insights.md` gives the Designer tools the same rule. *Opinion.*
* **DEC-C17.** DEC-C04 chose a command because the process that an MCP client starts has no person watching it. It names as a consequence that a model cannot start a sign-in. It did not weigh elicitation. MCP has an elicitation that carries an address: the client must show the whole address to the person and must not open it without consent (source 12). On the 2026-07-28 revision a tool asks for it in an input-required result and is called again afterwards (source 10). `PersonConfirmation` already works that way for a yes or no question, and the types of SDK 2.4.1 hold the address (`ElicitRequestParams.Mode` and `Url`, `InputRequest.ForElicitation`; read from the package on 2026-12-13, not run). What stays: the local host opens no browser (REQ-C11), the checks of REQ-C10 run before the address is given, and the model sees no token (REQ-C08). What changes: a tool call of a model can put a sign-in question in front of the person, who can decline it. And the local host listens on the loopback address between two tool calls, where the command listens inside one run. A client that declares no such elicitation gets the answer of SC-C06, as today. Unknown: which clients declare it. Gate: the start of CP9. Without this, a person who uses Epic inside a desktop client leaves it for a terminal at the first Index call and after every sign-in that ends. *Opinion.*
* **DEC-C18.** DEC-C08 lets a host add members to an answer without a marker. It says nothing about operations. Which operations a host offers is compiled into local Epic: the store ports outside the slice refuse every call (DEC-C06). A host that starts to offer dossiers is still refused by every local Epic that was built before. When this was weighed a host could not tell which local Epic calls it. A request now names local Epic and its build in `User-Agent` (4.2), which tells a host who calls and not what the host itself offers. Paging showed the cost once: a local Epic from before it is refused by a host with paging, with a message that says to update (4.2). Proposed: one answer of the host that states the version of the contract and the operations it offers. Local Epic reads it and refuses an operation that the host does not state, with the message of SC-C05. A host without that answer is taken as a host of the six operations of the slice, so the present host keeps working. Consequences: the contract has its marker from the first release on, so a later change that removes or renames a member has a number to raise. The three summary tools without a storage (4.6) get their date: the first host that states summaries. The alternative is to stay with DEC-C08 until a second version exists. That is less to build now, and it puts the first marker into a contract that is already released. Connected mode is not released (4.2), so adding the answer now breaks nobody. *Opinion.*

## 7. Implementation boundaries and acceptance

### 7.1 Phases

| Phase | Content | Needs a host | State |
| --- | --- | --- | --- |
| CP1 | Interfaces for the application operations; asynchronous writes; tools take the interfaces. No behaviour changes. | No | Built |
| CP2 | The HTTP contract and its fixtures; `Epic.Index.Data.Remote` against a stub; refusing store ports; the setting and the composition switch; `Epic.Infra.Hosted` with a token source that tests replace | No | Built |
| CP3 | The OAuth client, the token cache and the sign-in command, against a test authorization server | No | Built |
| CP4 | The scenarios against a real host | Yes | Proposed |
| CP5 | Paging of the two lists: the answer records, the function that cuts a page, the remote operations that join the pages, the fixtures. It does not wait for CP4. | No | Built |
| CP6 | Two storages in one installation: the storage argument of the Index tools, the launch member, the Connected indexes and Local indexes pages of the view. It does not wait for CP4. | No | Built |
| CP7 | A safe boundary for writes: a write names its storage (DEC-C15), the open-world hint of the Index tools in a connected installation (DEC-C16), an action and a budget for writes to the host, the storage in the result of a call. It does not wait for CP4. | No | Built |
| CP8 | A contract that can grow: the host states what it offers (DEC-C18), a throttled answer keeps its kind and its time to wait, a document is not fetched whole for every part, a list in pages gets a time limit and reports progress. Built against the reference host, as CP5 was. | No | Proposed |
| CP9 | Sign-in in the client (DEC-C17), a sign-out that tells the authorization server, a new sign-in for a scope that is missing, the kept sign-in on macOS and Linux (DEC-C05). Built against the test authorization server, as CP3 was. | No | Proposed |

CP4 starts from here: a host that serves the contract of chapter 4, a client registration at its authorization server, and the scenarios by hand. The points that only a real authorization server settles are DEC-C10, DEC-C11 and DEC-C12: whether it issues a refresh token for the request that local Epic makes.

CP1 can merge on its own. It is checked by the tests that exist.

CP7, CP8 and CP9 come from the comparison of 2026-12-13. Their order and what each holds are in 7.3. CP7 is built, and 4.6 says how.

### 7.2 Requirement to check

| Requirement | Source boundary | Phase | Check |
| --- | --- | --- | --- |
| REQ-C01 | `Epic.Index.Data.Remote` | CP2, CP4 | CHK-C01, local: the fixtures against a stub; external: SC-C02 by hand |
| REQ-C02 | `Epic.Modules.Index` | CP1, CP2, CP7 | CHK-C02, local: the stored payloads of the six tools replayed in both modes, where one member differs, the storage that answered; the tools of both modes listed over the wire and compared by name, input and output |
| REQ-C03 | `Epic.Mcp.Host`, `Epic.Modules.Index` | CP1, CP6 | CHK-C03, local: the existing default suite without the setting; the module registers nothing of a host; a call that names the connected storage is refused |
| REQ-C04 | `Epic.Index.Data.Remote` | CP2 | CHK-C04, local: a stub that refuses connections; the local Index tables are compared before and after |
| REQ-C05 | `Epic.Index.Data.Remote` | CP2 | CHK-C05, local: SC-C03 and SC-C04 against a stub |
| REQ-C06 | `Epic.Index.Data.Remote`, `Epic.Modules.Index` | CP2, CP6 | CHK-C06, local: every Index tool outside the slice that names an index, with the connected storage named and, for a read, once more with none, against a server whose local database does not exist, so a call that opened it would fail in another way |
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
| REQ-C17 | `Epic.Modules.Index` | CP6 | CHK-C17, local: SC-C11 against the reference host and a local database of the test (`ConnectedIndexToolTests`): the writes are answered from the local database, the host is asked nothing, and the catalog of the host does not list the index; the three tools that take a request ID answer from the local database |
| REQ-C18 | `src/web-app` | CP6 | CHK-C18, local: SC-C12 in a browser against the test host of the web app (`index-workspace.spec.ts`); the addresses, the two entries and the calls of a local page in the unit tests of the web app. Not checked: the view inside a desktop client against a real host |
| REQ-C19 | `Epic.Modules.Index`, `src/web-app` | CP7 | CHK-C19, local: SC-C13 for each of the six tools that write, against the reference host and a local database (`ConnectedIndexToolTests`): invalid input, the write outcome Rejected, the two storages in the message, no index in the local catalog and nothing asked of the host. The standalone half is the existing suite, whose writes name no storage. The own pages of the view name the host in a connected installation and nothing in a standalone one (`index-gateway.test.ts`, `index-workspace.spec.ts`) |
| REQ-C20 | `Epic.Modules.Index` | CP7 | CHK-C20, local: SC-C16 (`ConnectedIndexToolTests`): fifteen tools take a storage, and exactly those declare the open world in connected mode and none in standalone mode. Not checked: what a client does with the hint |
| REQ-C21 | `Epic.Modules.Index` | CP7 | CHK-C21, local: SC-C14 against the reference host and a local database; the output schema of the fifteen tools in the listing of CHK-C20; the stored payloads, which name `local`; a resource compared with the result of its read tool (`IndexPromptResourceTests`) |
| REQ-C22 | `Epic.Modules.Index`, `Epic.Mcp.Host` | CP7 | CHK-C22, local: SC-C15 against the reference host, with an allow-list without the action and with a spent budget (`ConnectedIndexToolTests`); the budget alone, with the numbers of production (`SharingBudgetTests`); the action with a budget is a constant of a module (`PublishingActionTests`). Not checked: a write to a real host |
| REQ-C23 | `Epic.Index`, `Epic.Index.Domain`, `Epic.Modules.Index` | After CP3 | CHK-C23, local: the bounds of a new index, folder and upload, and values longer than them restored through `KnowledgeIndex.Restore` and `MarkdownDocument.Create` (`KnowledgeIndexTests`, `IndexDocumentUploadTests`); `index_create`, `index_folder_create`, `index_upload` and `index_dossier_upload` refuse a value over its bound in standalone mode and store nothing, and each bounded parameter states its bound in its description (`IndexToolTests`). The refusal of a repeat follows from the admission, which runs before the store is called; no test repeats a stored upload, and none reads an over-bound row through the SQL store |
| REQ-C24 | `Epic.Mcp.Host` | CP2 | CHK-C24, local: `HostedModeTests.ReadForServer_*` with `MCP_ALLOWED_WORKSPACES` set to a list and to the empty value, unset, in standalone mode, and for a server without the Index module; `HostedCommandTests.RunAsync_SignInWhileTheWorkspaceLimitIsSet_SignsIn`; the process test `CompositionTests.Start_ConnectedWhileTheWorkspaceLimitIsSet_ExitsBeforeProtocolOutput` |
| REQ-C25 | `Epic.Infra.Hosted`, sign-in command | CP3 | CHK-C25, local: a sign-in and a sign-out while a renewal holds the lock (`HostSignInTests`); the kept sign-in with a file that another process holds for a moment and for good: retried, then sign-in unavailable, with no draft left (`ProtectedHostTokenStoreTests`, `CachedHostAccessTokensTests`); both commands for a failure that remains (`HostedCommandStoreFailureTests`); a renewal whose caller is cancelled, and one that the authorization server does not answer within its budget (`CachedHostAccessTokensTests`); the tool message for a kept sign-in that cannot be read (`ConnectedIndexToolTests.SliceTool_KeptSignInCannotBeReadNow_SaysTheCauseIsOnThisPcAndSendsNothing`) |

* A check marked local proves behaviour against a stub or a test server. It proves nothing about a real host or a real authorization server. Only CP4 does.
* Nothing is merged that changes the default suite's result without the setting.

### 7.3 Roadmap after CP6

On 2026-12-13 the implementation was compared with the 2026-07-28 revision of the MCP specification (sources 9 to 12) and read for what can go wrong between a local Epic and a host. This section orders what that found, together with what this document had already left open. Each point that is not a decision says which of the two it is. A proposed phase gets its requirements and its checks when it is taken up.

**The order.** Connected mode is not released (4.2). Until the first release, a change of the HTTP contract or of the inputs of a tool breaks nobody. After it, each such change needs the marker of DEC-C08. So everything that changes a contract comes before the release.

| Order | Work | Changes a contract |
| --- | --- | --- |
| 1 | Corrections without a phase | No |
| 2 | CP7: a safe boundary for writes. Built | The Index tools |
| 3 | CP4: the scenarios against a real host, with the additions below | No |
| 4 | CP8: a contract that can grow | The HTTP contract |
| 5 | CP9: sign-in in the client | No |
| 6 | The first release of connected mode. The marker of the contract starts here (DEC-C18) | No |
| 7 | After the release: workspaces that line up, dossiers and summaries on a host, the other modules | Additions only |

CP7 did not wait for CP4, as CP5 and CP6 did not. CP8 and CP9 can run in either order.

**Corrections without a phase.**

* A host that throttles answers 429 with the kind Throttled (`tests/Contracts/index-api/README.md`). Local Epic raises `IndexStorageException` for it (4.2), which a tool reports as unavailable (`IndexFailures.Classify`). The kind is lost. Decided in CP2, new as a cost.
* The text of the `workspaceId` argument of `index_create` named `workspace_catalog` as a place to find the ID. In a connected installation that tool lists the workspaces of the PC, which the host does not know (DEC-C09). Built: the text names the workspaces that `index_catalog` lists for the storage that will keep the index (`IndexTools.cs`). No other Index tool named `workspace_catalog`.
* A request to the host named nothing of its sender. Built: it names local Epic and the version of its build in `User-Agent` (4.2). A host may ignore it. The sign-in requests carry no such header (`SignInHttp`).
* A host offers an MCP endpoint next to the Index API (DEC-C02). `docs/client-setup.md` does not say what a person gets who registers that endpoint next to a connected local Epic. A host that names its Index tools as local Epic does shows a model every Index tool twice, and no name says which of the two reaches what. Unknown: the names of the tools of a host, which is outside this repository. Gate: CP4. New.

**CP7: a safe boundary for writes.** Built on 2026-12-13. How it works is in 4.6, and what it leaves open is under "Limits of CP7" there.

* DEC-C15 and DEC-C16, decided by the owner on 2026-12-13 (REQ-C19, REQ-C20).
* A write to the host drew only on the general budget of 500 calls a second. The small budget for publishing holds `reviews.publish` alone (`RateLimitedAuthorization.PublishingActions`), and an upload to a host is also a write in a person's name that other people read. Built: a write to the host needs the action `index.share` and draws on a budget of its own (REQ-C22). The action was not in the proposal. It came with the budget, which belongs to an action, and it lets one PC be kept from writing to the host at all.
* No result of an Index tool named the storage that answered. Built: every result of a tool that takes a storage does, in both modes, so a model that works with both sets of indexes can tell them apart (REQ-C21).

**CP4: added to what 7.1 names.**

Sign-in is measured here against the rules that the MCP specification gives a client (source 9). The specification writes them for a client that calls an MCP server. Local Epic calls the Index API beside it, so the rules bind it by choice and not by conformance. They are the measure because the Index API and the MCP endpoint of a host can share one protected resource (4.3).

| Rule of the specification | Local Epic | Where this document stands |
| --- | --- | --- |
| A client must name the resource in the authorization request and the token request (RFC 8707) | Sends none | DEC-C11, to confirm in CP4. Try the parameter against the real authorization server and record its answer |
| A client must refuse an authorization server that lists no PKCE method | Accepts it and sends S256 | Decided in 4.3, without a gate. Keep it as a recorded exception for the server that needs it, or drop it |
| A client should ask for the scopes of the challenge, and only without them for all of `scopes_supported` | Asks for all of `scopes_supported` | Decided in 4.3, new as a deviation. Read the `scope` of the challenge when a host sends one |
| A client must look for the metadata at the well-known path when the challenge names none | Reads the challenge only | Decided in 4.3: the contract makes a host name its metadata in the challenge, so the fallback would never run. No change proposed |

* Which trace headers a request to the host carries is decided nowhere. `HostTransport.CreatePrimaryHandler` sets no propagator, so the default of .NET applies when a person turns tracing on (the telemetry settings in `docs/security-configuration.md`). REQ-C14 lists what local Epic does not send, and these headers are not on it. Unknown: what leaves. Gate: CP4, by reading the requests that the real host receives. Proposed: the trace ID crosses, so one call can be followed from the client to the host. Baggage does not, because a client chooses its content. New.
* The view inside a desktop client against a real host, which CHK-C18 leaves unchecked (7.2). Known, now with a place.

**CP8: a contract that can grow.**

* DEC-C18.
* The answer to a throttled request carries the time to wait, and local Epic passes it on, as the budget for publishing does (`PublishBudgetExceededException`). New.
* `index_document_read` returns one part of a document, and for each part local Epic fetches the whole text from the host: OP-C06 returns the whole text and the tool layer cuts it (4.2, `RemoteIndexDocuments.ReadMarkdownAsync`). A part holds 20,000 characters by default and at most 50,000 (`TextWindow`). A document of the largest size, 10 MiB of ASCII, is fetched more than 500 times when it is read to its end with the default part. Decided in CP2, new as a cost. Proposed: the host says whether the text changed since the last fetch, or the contract takes the offset and the limit. Which of the two is for CP8 to settle.
* The time of a list read has no bound of its own (limits of the paging, 4.2). Proposed: one limit for the whole read, and progress to the client while the pages arrive. A known limit, now with a place.

**CP9: sign-in in the client.**

* DEC-C17.
* `sign-out` removes the kept sign-in and does not tell the authorization server (`HostSignIn.SignOut`, 5.1), so the refresh token stays valid there until it ends. Proposed: revoke it when the authorization server names a revocation endpoint (source 13). New.
* Every 403 is reported as not authorized (4.2). A 403 that says a scope is missing could lead to a new sign-in that asks for it next to the scopes the person already gave (source 9). New.
* The kept sign-in on macOS and Linux (DEC-C05, Unknown since CP3). `docs/secure-pat.md` names the store of each system for a token that a launcher reads: the Keychain and the Secret Service. Whether a refresh token, which changes while Epic runs, can be kept there without a native dependency is still the question of DEC-C05. Open, now with a place.

**After the release.** DEC-C09, and what the scope of this document excludes: dossiers and summaries on a host, and the Workspace, Reviews and Designer modules. The day a host offers summaries, the three tools without a storage need the argument (4.6), and DEC-C18 says when that day is. A local copy with sync stays excluded.

**Not part of connected mode.** The same comparison found four points that every installation has. Three were built on 2026-12-13. The fourth, the size of the list of tools, is open: what to cut is not decided.

* A read of an Index resource that does not exist was answered with error code -32603, where the 2026-07-28 revision names -32602 for a resource that is not found (source 10). Built: a resource read that fails as not found is answered with -32602 (`ResourceFailures`). A client of an older revision, where the code was -32002, gets -32602 as well, which is what the SDK asks of new code. Every other failure of a read keeps -32603. The finding named `ReviewsToolPolicy` too, and that did not hold: neither resource of Reviews fails as not found, and the retained reviews of a workspace that is not registered are read without a failure. Reviews follows the same rule, and no test reaches it there.
* The list of tools is 183 KB for the 38 tools that a client without MCP Apps gets from the Workspace, Index, Reviews and Workspace catalog modules. 107 KB of it are output schemas (measured on 2026-12-13).
* The result of `server/discover` had a lifetime of zero, where the lists have five minutes. Built: it has the lifetime of the lists (`FixedPrimitiveLists.KeepDiscovery`). What it states is set before the transport starts, as the lists are: the protocol versions, the capabilities and the instructions.
* No test held the order of the list of tools, which the 2026-07-28 revision asks to be the same every time (source 11). Built: a test lists the tools of two servers of the full composition and compares the names in their order (`CompositionToolSurfaceTests`). The SDK lists tools in the order they were added, so the test holds that Epic adds them in one order. Both servers run in one process. No test compares two processes: two runs of the host on 2026-12-13 listed the tools in the same order.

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
9. MCP specification, revision 2026-07-28, Authorization, with its pages on authorization server discovery and security considerations; modelcontextprotocol.io; read 2026-12-13. Supports: the four rules for a client and the new sign-in for a missing scope in 7.3.
10. MCP specification, revision 2026-07-28, Changelog; modelcontextprotocol.io; read 2026-12-13. Supports: the input-required result in DEC-C17 and the error code of a resource that is not found in 7.3.
11. MCP specification, revision 2026-07-28, Tools, and `ToolAnnotations` in the schema of that revision; modelcontextprotocol.io; read 2026-12-13. Supports: what the open-world hint says and how far a client trusts it in DEC-C16, and the order of the list of tools in 7.3.
12. MCP specification, revision 2026-07-28, Elicitation; modelcontextprotocol.io; read 2026-12-13. Supports: the elicitation with an address in DEC-C17.
13. RFC 7009, OAuth 2.0 Token Revocation; IETF. Supports: the revocation proposed for CP9 in 7.3.
