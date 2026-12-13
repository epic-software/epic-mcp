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

**Numbered files** (`01-…` to `59-…`, with `21a-…` behind `21-…`) are one workflow in order. `01-…` to `21-…` are the first slice, which every host serves: an empty catalog, an index, a folder, an upload and its repeats, the listings, a document, the refusals on the way, each list once more in two pages, and two requests for a list that a host refuses. `21a-…` belongs to the first slice too: the upload of the passage that later files read and cite. From `22-…` on come the answer in which a host states what it offers, the operations beyond the first slice, and the read of a text that the caller holds. A host that offers a part of those operations states its own list in `22-…`, replays the files of that part and skips the others. A host replays the files in that order, as one signed-in person who may read and write Index data, against a workspace with the ID `10000000-0000-0000-0000-000000000010`, the code `fixture-workspace` and the name `Fixture workspace`, without indexes.

| Files | Operation | What a host needs besides |
| --- | --- | --- |
| `01-…` to `21a-…` | The six of the first slice | Nothing |
| `22-…` | The answer about what the host offers | Nothing; its `operations` are those of the host |
| `23-…` to `28-…` | `admitDocument` | Nothing |
| `29-…`, `30-…` | `readDocumentOriginal` | Nothing |
| `31-…` | `readDocument` | `admitDocument`: the document is the one of `23-…` |
| `32-…` | `readDocument` | An `ETag` with its texts |
| `33-…`, `45-…` to `47-…` | `listDossiers` | From `45-…` on `saveDossier` and `uploadDossierSource` |
| `34-…` to `39-…`, `44-…` | `saveDossier` | Nothing |
| `40-…` to `43-…` | `uploadDossierSource` | `saveDossier` |
| `48-…` to `50-…` | `readDossier` | `saveDossier` and `uploadDossierSource` |
| `51-…`, `52-…` | `readDossierPage` | `saveDossier` |
| `53-…`, `54-…` | `readDossierSource` | `saveDossier` |
| `55-…`, `56-…` | `readDossierDraft` | `saveDossier` and `uploadDossierSource` |
| `57-…` to `59-…` | `readDossierActivity` | `saveDossier` and `uploadDossierSource` |

No part needs the admission of a document, except `31-…`, which reads the admitted one. The reads of a dossier show what `34-…`, `40-…` and `44-…` stored, because no other operation makes a dossier. A host that offers such a read without the two writes puts that dossier into its storage by other means, or leaves the file out. Three placeholders of the dossiers come from `48-…`; without that file a replayer takes them from the first answer that holds them. `IndexApiReplayTests` replays the files for a host of the first slice, for one with each part alone, for one with the original bytes and the dossiers, and for one with everything.

These values are chosen by the host and differ per run:

| Placeholder | Taken from |
| --- | --- |
| `{{folderId}}` | `id` in the answer of `04-create-folder` |
| `{{documentId}}` | `receipt.documentId` in the answer of `07-upload` |
| `{{passageId}}` | `receipt.documentId` in the answer of `21a-upload-passage` |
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

**Files that start with `stub-`** are answers that a caller cannot make a host give: a refused token, a refusal by the request pipeline, a failing store, an unexpected failure, a refusal with a status that no rule below names. They state the form of those answers that local Epic understands. They are tested against a stub and are not replayed against a host.

## Rules that the fixtures show

* A successful answer has status 200, also when it created something.
* A successful answer repeats what the request named, character for character: a created index its `workspaceId` and `shortKey`, a created folder its `workspaceId`, `indexKey` and `name`, a receipt its `uploadId`, `destination`, `folderId` and `originalFileName`, and every folder of a list its `workspaceId` and `indexKey`. Every document of a list is in a folder of that same list, over all its pages. The `size` of a receipt is the number of bytes of the content that was sent: the UTF-8 of `contentText`, or the decoded `contentBase64`. Local Epic takes an answer that names something else for no confirmation: a read fails, and a write has an unknown outcome.
* The ID of a document is eight characters of `0123456789abcdefghjkmnpqrstvwxyz`, also the one that the host chooses for an upload, and its size is at most 10,485,760 bytes. Local Epic does not use an answer that says anything else of a document.
* A failure answer of an operation is the failure record of Epic's tools: `code`, `failure`, `message` and `writeOutcome`, and for the admission of a document that conflicts also `member`. The status follows the failure kind: Validation 400, Forbidden 403, NotFound 404, Conflict 409, Throttled 429, OutcomeUnknown 500, Unavailable 503.
* An upload is a `PUT` under its upload ID. Sending it again with the same content answers with the same receipt and `created: false`. An upload that is refused after it began (no such index or folder, another upload with its ID or filename) states `writeOutcome: NotCommitted`; one that is refused before (a value that breaks a rule, no such workspace) states `Rejected`.
* A failed write states in `writeOutcome` what the host knows of it. `Rejected` says that this attempt stored nothing. `NotCommitted` says more: the write is not stored, and no earlier send of it is either, so the app releases the upload that it kept for a repeat. A host states it only when it has looked for the earlier send. Local Epic passes on what the host states with a 404 or 409 of an upload, and with a 429 or a status of 500 and higher of every write. With another refusal it reports `Rejected`, whatever the answer states. A write that fails with a status of 500 or higher without one of these two values has an unknown outcome.
* The `message` of a failure is read by a person and by a model, and it is logged, so it holds no secret and no internal path. Local Epic uses it with the statuses 400, 403, 404, 409 and 503 and with a failed write of unknown outcome, as one line of at most 300 characters without control characters. `traceId` is optional and consists of letters, digits and hyphens. A message or a trace ID that repeats an access token of the call, or twelve characters in a row of one, is left out, and local Epic says its own words instead.
* A successful answer holds no access token. Local Epic does not use one that repeats a token of the call in a text or a name of its JSON, in the text of a document or in original bytes: a read fails, and a write has an unknown outcome. The whole token counts, and so do 32 characters in a row of the part that no other token has: the signature of a signed token with two dots, what follows the first dot of a token with another number of dots, and all of a token without one. The header and the first claims of a JWT, such as `aud` and `iss`, are the same in every token of one server, so a document that shows another token of that server is still read.
* A document is returned whole as `text/markdown`, in UTF-8. The body is the text of the document, or of a source of a dossier revision. The host leaves out the one byte order mark that the stored file may start with, and adds none of its own: `IIndexDocuments.ReadMarkdownAsync` of the open application layer gives the text in this form. Local Epic removes nothing, so a U+FEFF at the start of the body is content.
* A host may give the text a strong `ETag`. Local Epic keeps a text that has one in memory, within a bound, and names the tag in `If-None-Match` at the next read of that address. The tag in these files is the SHA-256 digest of the text. A tag means something to the host alone, so a host may build it in another way; a replayer then compares that the tag is there and sends back the one the host gave. A host that still has that text answers 304 without a body, after it checked the token and the document as for any read. A host that gives no `ETag`, or a weak one, is sent no `If-None-Match` and answers every read with the text.
* A host that refuses a request because it handles too many answers 429 and may name the seconds to wait in `Retry-After`, as a whole number. Local Epic reports a throttle with that time, at least one second and at most one hour. It does not read a `Retry-After` that is a date.
* A list is answered in pages. A request states the largest body it wants in `maxBytes`, and the answer names the page that follows in `next`, which is null on the last page. A host may give a smaller page than was asked for; the fixtures ask for 4 MiB where a list of a few hundred bytes is to come in one page. Of the two lists of an answer, the one whose entries refer to the other comes first: documents before folders, indexes before workspaces. The dossiers of an index are one list, given in the order of their IDs: a title can change between two pages, and an ID cannot. Local Epic sorts the whole list by title. A request without `maxBytes`, and one with an `after` that the host cannot place, are refused as validation failures.
* Local Epic ignores a member it does not know, so a host may add members. A member that is missing or null where a record needs a value makes the answer unusable.
* The original bytes of a document are given at `GET …/documents/{documentId}/original` as `application/octet-stream`, with their line endings and their byte order mark. Local Epic makes a copy of a document from these and not from its text, so that the copy has the size of the original.
* A document that keeps its ID is a `PUT` under that ID, with the name of its folder, its filename, its content in base64 and, when there are any, its title and its description. The host checks the form of the ID and computes the digest. Sending the same content again answers `created: false`. An ID that holds other content and a filename that is taken in that folder are a conflict, and the host says which in `member`: `documentId` or `fileName`. From a host that states no `member` local Epic names both. A missing index or folder is not found.
* A dossier is saved with a `PUT` under its revision ID. The body is the whole draft and always holds `dossierId` and `revisionId`; a host refuses a draft whose IDs are not those of the address. Saving the same draft again answers the same entry. A revision ID that was used for other content and a draft that does not follow the newest revision are a conflict, and a cited passage that is not in its source breaks a rule. So do a draft without the `offset` of an embed or the `retrievedAt` of a source, and statements that add more than 524,288 characters to one page, where a statement counts each time it is placed. The draft that a host gives names the newest revision twice, in `revisionId` and in `expectedRevisionId`, so that a save of it is refused when the dossier changed since. Local Epic does not use a draft without that. An upload to a dossier is a `PUT` under the ID of the revision it makes, and its refusals state `writeOutcome` as those of any upload do.
* Local Epic uses an answer to an operation beyond the first slice only when it is about what the request named: the dossier ID, the revision ID, the page ID or the document ID of the address. The answer about a document that keeps its ID also names the size of the content that was sent and, with `created: true`, the filename. A history names no dossier: it holds at most 25 revisions, newest first, at least one when the request names no place, and `nextBeforeSequence` is null or the `sequence` of the last one. A host may give fewer when their titles are long. Another answer to a read is a failure, and to a write it leaves the outcome unknown.
* The `message` of a refusal of an operation beyond the first slice is for other callers of a host. Local Epic does not pass it on: it tells the refusal in words of its own, chosen by the status, `writeOutcome` and `member`.
* A request that a host refuses as too large answers 413, and one that it throttles answers 429. Neither is carried out, so local Epic reports neither as a write whose outcome is unknown.
* A host states what it offers at `GET /api/index/contract`: `{ "version": 1, "operations": [ ] }`, with the operations by the names `catalog`, `sources`, `createIndex`, `createFolder`, `upload`, `readDocument`, `listDossiers`, `readDossier`, `readDossierPage`, `readDossierSource`, `readDossierDraft`, `readDossierActivity`, `saveDossier`, `uploadDossierSource`, `admitDocument` and `readDocumentOriginal`. The path needs a token like every other. Local Epic reads the answer before an operation beyond the first six and keeps it for five minutes. It refuses an operation that the answer does not name before it sends anything of it, and it ignores a name it does not know. A list that holds anything but names is malformed: local Epic then refuses the operation and asks again at the next one. A host that answers 404 there is taken as a host of the first six operations. The version is raised when a member or an operation is removed or renamed; from a host with a higher version than it knows, local Epic uses the first six operations only. It reads `version` before anything else, so an answer of a higher version may have other members and another form of `operations`. It stays a JSON object with a whole number as its `version`.

## Changes that a host that replays the files has to follow

* 13 December 2026. `29-…`, `34-…` to `39-…`, `48-…`, `49-…`, `53-…` and `55-…` read or cite the passage that `21a-…` uploads, and no longer the document that `23-…` admits. A host without `admitDocument` could not answer them. New are the file `21a-upload-passage` and its placeholder `{{passageId}}`, which a replayer takes from the answer of that file. The document of `23-…` to `25-…` is named `admitted.md`, because `passage.md` is taken. Its ID, its content and `31-…` are as they were.
* 13 December 2026. Local Epic holds an answer to more of the rules above: the size in a receipt and in the answer about a document that keeps its ID, the form of a document ID and the bound of a size, the newest revision named twice in a draft, at least one revision in a history asked for from the start, names alone in the list of operations, and no access token in a successful answer. An outcome counts only with the statuses that the rules name. A host that answers the files as they are stored follows all of them.

## Maintenance

`IndexApiContractTests` in `tests/Epic.ContractTests/ConnectedMode` checks every file. To write the numbered files again from the reference host of the tests, run that class with `EPIC_REGENERATE_INDEX_API_FIXTURES=1` and review the difference. The `stub-` files are written by hand.
