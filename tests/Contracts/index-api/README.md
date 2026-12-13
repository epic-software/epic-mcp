# Index API fixtures

These files describe the HTTP contract between local Epic in connected mode and a host: the Index API, section 4.2 of the connected-mode design. That design is `docs/local-mcp-technical-design.md` in the platform repository; [where the design is kept](../../../docs/connected-mode-technical-design.md) names its four documents. Each file is one request and its answer. Local Epic's remote Index operations are tested against them, and a host replays them against itself.

## Format

```json
{
  "operation": "upload",
  "request": { "method": "PUT", "path": "/api/index/…", "query": { }, "body": { } },
  "answer": { "status": 200, "headers": { }, "contentType": "application/json; charset=utf-8", "body": { } },
  "connector": { "result": { } }
}
```

* `request` is what local Epic sends. `query` is present when the address has a query and holds its values, each to be escaped as a query value: for a list `maxBytes`, and `after` for a page that is not the first; for a dossier `revision`, when one is named; for a history `before`, when a place is named. `body` is present for a write and is JSON. Every request also carries `Authorization: Bearer <token>` and an `Accept` header; a write carries `Content-Type: application/json`. A request names local Epic and the version of its build in `User-Agent`, as `Epic.Mcp.Host/<version>`. A host may ignore that header. `headers` is present when the request carries a header to which the contract gives a meaning: `If-None-Match`. Its members are the names of the headers and its values are written as they stand in the message, so an entity tag keeps its quotes.
* `answer` is what the host gives. `headers` is present when the answer carries a header to which the contract gives a meaning, in the same form: `ETag` or `Retry-After`. A host that replays the files gives these headers too. The value of an `ETag` is its own, as the rules below say. `body` is the JSON of an answer with the media type `application/json`, `base64` holds the bytes of one with `application/octet-stream`, and `text` is the body of any other answer. An answer without `contentType` has no body.
* `connector` is what local Epic makes of the answer: `result`, or a `failure` with its kind, its `code` and, for a write, its `writeOutcome`. A throttle that named a time to wait also states `retryAfterSeconds`. These are the values a tool reports. It is absent in a file with a page that is not the last of its list, because local Epic reports a list only when it has every page, and in a file whose request local Epic does not send.
* `operation` is present in the files that start with `stub-` and names the operation that is called.

## Two kinds of fixtures

**Numbered files** (`01-…` to `59-…`) are one workflow in order. `01-…` to `21-…` are the first slice, which every host serves: an empty catalog, an index, a folder, an upload and its repeats, the listings, a document, the refusals on the way, each list once more in two pages, and two requests for a list that a host refuses. From `22-…` on come the answer in which a host states what it offers and the operations beyond the first slice: a document that keeps the ID it has elsewhere (`23-…` to `28-…`), the original bytes of a document (`29-…` and `30-…`), the text of a document that the caller holds (`31-…` and `32-…`), and the dossiers with their refusals (`33-…` to `59-…`). A host that offers a part of those operations replays the files of that part and states its own list in `22-…`. A host replays the files in that order, as one signed-in person who may read and write Index data, against a workspace with the ID `10000000-0000-0000-0000-000000000010`, the code `fixture-workspace` and the name `Fixture workspace`, without indexes.

These values are chosen by the host and differ per run:

| Placeholder | Taken from |
| --- | --- |
| `{{folderId}}` | `id` in the answer of `04-create-folder` |
| `{{documentId}}` | `receipt.documentId` in the answer of `07-upload` |
| `{{sourcesCursor}}` | `next` in the answer of `16-sources-first-page` |
| `{{catalogCursor}}` | `next` in the answer of `18-catalog-first-page` |
| `{{dossiersCursor}}` | `next` in the answer of `46-dossiers-first-page` |
| `{{mainPageRevisionId}}` | `mainPage.revisionId` in the answer of `48-read-dossier` |
| `{{subpageRevisionId}}` | `subpages[0].revisionId` in the answer of `48-read-dossier` |
| `{{dossierSourceId}}` | `id` of the source `notes.md` in the answer of `48-read-dossier` |
| `{{uploadSavedAt}}` | `revisions[0].createdAtUtc` in the answer of `57-read-dossier-activity` |
| `{{dossierSavedAt}}` | `revisions[1].createdAtUtc` in the answer of `57-read-dossier-activity` |

A replayer puts its own values in place of the placeholders before it sends a later request and before it compares a later answer. A cursor means something to the host alone, so a replayer does not compare the `next` of a first page with a stored value: it takes the text the host gave, which must be there, and sends it back as `after`.

`16-…` to `19-…`, `46-…` and `47-…` ask for pages of one byte (`maxBytes=1`). A page holds at least one entry while entries remain, so each of these pages holds exactly one, whatever the JSON of the host looks like. `20-…`, `21-…` and `39-…` are sent by another caller than local Epic: a list asked for without `maxBytes`, which is what a local Epic from before the lists were paged sends, a page asked for after a cursor that the host never gave, and a draft that is sent to the address of another revision than its own. Local Epic sends `22-…` by itself before the first operation beyond the first slice.

**Files that start with `stub-`** are answers that a caller cannot make a host give: a refused token, a refusal by the request pipeline, a failing store, an unexpected failure. They state the form of those answers that local Epic understands. They are tested against a stub and are not replayed against a host.

## Rules that the fixtures show

* A successful answer has status 200, also when it created something.
* A successful answer repeats what the request named, character for character: a created index its `workspaceId` and `shortKey`, a created folder its `workspaceId`, `indexKey` and `name`, a receipt its `uploadId`, `destination`, `folderId` and `originalFileName`, and every folder of a list its `workspaceId` and `indexKey`. Every document of a list is in a folder of that same list, over all its pages. Local Epic takes an answer that names something else for no confirmation: a read fails, and a write has an unknown outcome.
* A failure answer of an operation is the failure record of Epic's tools: `code`, `failure`, `message` and `writeOutcome`. The status follows the failure kind: Validation 400, Forbidden 403, NotFound 404, Conflict 409, Throttled 429, OutcomeUnknown 500, Unavailable 503.
* An upload is a `PUT` under its upload ID. Sending it again with the same content answers with the same receipt and `created: false`. An upload that is refused after it began (no such index or folder, another upload with its ID or filename) states `writeOutcome: NotCommitted`; one that is refused before (a value that breaks a rule, no such workspace) states `Rejected`.
* A failed write states in `writeOutcome` what the host knows of it. `Rejected` says that this attempt stored nothing. `NotCommitted` says more: the write is not stored, and no earlier send of it is either, so the app releases the upload that it kept for a repeat. A host states it only when it has looked for the earlier send. Local Epic passes on what the host states with a 404 or 409 of an upload, and with a 429 or a status of 500 and higher of every write. With another refusal it reports `Rejected`. A write that fails with a status of 500 or higher without one of these two values has an unknown outcome.
* The `message` of a failure is read by a person and by a model, and it is logged, so it holds no secret and no internal path. Local Epic uses it with the statuses 400, 403, 404, 409 and 503 and with a failed write of unknown outcome, as one line of at most 300 characters without control characters. `traceId` is optional and consists of letters, digits and hyphens. A message or a trace ID that repeats an access token of the call, or twelve characters in a row of one, is left out, and local Epic says its own words instead.
* A document is returned whole as `text/markdown`, in UTF-8. The body is the text of the document, or of a source of a dossier revision. The host leaves out the one byte order mark that the stored file may start with, and adds none of its own: `IIndexDocuments.ReadMarkdownAsync` of the open application layer gives the text in this form. Local Epic removes nothing, so a U+FEFF at the start of the body is content.
* A host may give the text a strong `ETag`. Local Epic keeps a text that has one in memory, within a bound, and names the tag in `If-None-Match` at the next read of that address. The tag in these files is the SHA-256 digest of the text. A tag means something to the host alone, so a host may build it in another way; a replayer then compares that the tag is there and sends back the one the host gave. A host that still has that text answers 304 without a body, after it checked the token and the document as for any read. A host that gives no `ETag`, or a weak one, is sent no `If-None-Match` and answers every read with the text.
* A host that refuses a request because it handles too many answers 429 and may name the seconds to wait in `Retry-After`, as a whole number. Local Epic reports a throttle with that time, at least one second and at most one hour. It does not read a `Retry-After` that is a date.
* A list is answered in pages. A request states the largest body it wants in `maxBytes`, and the answer names the page that follows in `next`, which is null on the last page. A host may give a smaller page than was asked for; the fixtures ask for 4 MiB where a list of a few hundred bytes is to come in one page. Of the two lists of an answer, the one whose entries refer to the other comes first: documents before folders, indexes before workspaces. The dossiers of an index are one list. A request without `maxBytes`, and one with an `after` that the host cannot place, are refused as validation failures.
* Local Epic ignores a member it does not know, so a host may add members. A member that is missing or null where a record needs a value makes the answer unusable.
* The original bytes of a document are given at `GET …/documents/{documentId}/original` as `application/octet-stream`, with their line endings and their byte order mark. Local Epic makes a copy of a document from these and not from its text, so that the copy has the size of the original.
* A document that keeps its ID is a `PUT` under that ID, with the name of its folder, its filename, its content in base64 and, when there are any, its title and its description. The host checks the form of the ID and computes the digest. Sending the same content again answers `created: false`. An ID that holds other content and a filename that is taken in that folder are a conflict, and a missing index or folder is not found.
* A dossier is saved with a `PUT` under its revision ID. The body is the whole draft and always holds `dossierId` and `revisionId`; a host refuses a draft whose IDs are not those of the address. Saving the same draft again answers the same entry. A revision ID that was used for other content and a draft that does not follow the newest revision are a conflict, and a cited passage that is not in its source breaks a rule. An upload to a dossier is a `PUT` under the ID of the revision it makes, and its refusals state `writeOutcome` as those of any upload do.
* Local Epic uses an answer to an operation beyond the first slice only when it is about what the request named: the dossier ID, the revision ID, the page ID or the document ID of the address. Another answer to a read is a failure, and to a write it leaves the outcome unknown.
* The `message` of a refusal of an operation beyond the first slice is for other callers of a host. Local Epic does not pass it on: it tells the refusal in words of its own, chosen by the status and `writeOutcome`.
* A request that a host refuses as too large answers 413, and one that it throttles answers 429. Neither is carried out, so local Epic reports neither as a write whose outcome is unknown.
* A host states what it offers at `GET /api/index/contract`: `{ "version": 1, "operations": [ ] }`, with the operations by the names `catalog`, `sources`, `createIndex`, `createFolder`, `upload`, `readDocument`, `listDossiers`, `readDossier`, `readDossierPage`, `readDossierSource`, `readDossierDraft`, `readDossierActivity`, `saveDossier`, `uploadDossierSource`, `admitDocument` and `readDocumentOriginal`. The path needs a token like every other. Local Epic reads the answer before an operation beyond the first six and keeps it for five minutes. It refuses an operation that the answer does not name before it sends anything of it, and it ignores a name it does not know. A host that answers 404 there is taken as a host of the first six operations. The version is raised when a member or an operation is removed or renamed; from a host with a higher version than it knows, local Epic uses the first six operations only.

## Maintenance

`IndexApiContractTests` in `tests/Epic.ContractTests/ConnectedMode` checks every file. To write the numbered files again from the reference host of the tests, run that class with `EPIC_REGENERATE_INDEX_API_FIXTURES=1` and review the difference. The `stub-` files are written by hand.
