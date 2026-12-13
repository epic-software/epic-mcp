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

* `request` is what local Epic sends. `query` is present for a list and holds the values of the query, each to be escaped as a query value: `maxBytes`, and `after` for a page that is not the first. `body` is present for a write and is JSON. Every request also carries `Authorization: Bearer <token>` and an `Accept` header; a write carries `Content-Type: application/json`. A request names local Epic and the version of its build in `User-Agent`, as `Epic.Mcp.Host/<version>`. A host may ignore that header. `headers` is present when the request carries a header to which the contract gives a meaning: `If-None-Match`.
* `answer` is what the host gives. `headers` is present when the answer carries a header to which the contract gives a meaning: `ETag` or `Retry-After`. `body` is the JSON of an answer with the media type `application/json`. `text` is the body of any other answer. An answer without `contentType` has no body.
* `connector` is what local Epic makes of the answer: `result`, or a `failure` with its kind, its `code` and, for a write, its `writeOutcome`. A throttle that named a time to wait also states `retryAfterSeconds`. These are the values a tool reports. It is absent in a file with a page that is not the last of its list, because local Epic reports a list only when it has every page, and in a file whose request local Epic does not send.
* `operation` is present in the files that start with `stub-` and names the operation that is called.

## Two kinds of fixtures

**Numbered files** (`01-…` to `21-…`) are one workflow in order: an empty catalog, an index, a folder, an upload and its repeats, the listings, a document, the refusals on the way, each list once more in two pages, and two requests for a list that a host refuses. A host replays them in that order, as one signed-in person who may read and write Index data, against a workspace with the ID `10000000-0000-0000-0000-000000000010`, the code `fixture-workspace` and the name `Fixture workspace`, without indexes.

Four values are chosen by the host and differ per run:

| Placeholder | Taken from |
| --- | --- |
| `{{folderId}}` | `id` in the answer of `04-create-folder` |
| `{{documentId}}` | `receipt.documentId` in the answer of `07-upload` |
| `{{sourcesCursor}}` | `next` in the answer of `16-sources-first-page` |
| `{{catalogCursor}}` | `next` in the answer of `18-catalog-first-page` |

A replayer puts its own values in place of the placeholders before it sends a later request and before it compares a later answer. A cursor means something to the host alone, so a replayer does not compare the `next` of a first page with a stored value: it takes the text the host gave, which must be there, and sends it back as `after`.

`16-…` to `19-…` ask for pages of one byte (`maxBytes=1`). A page holds at least one entry while entries remain, so each of these pages holds exactly one, whatever the JSON of the host looks like. `20-…` and `21-…` are sent by another caller than local Epic: a list asked for without `maxBytes`, which is what a local Epic from before the lists were paged sends, and a page asked for after a cursor that the host never gave.

**Files that start with `stub-`** are answers that a caller cannot make a host give: a refused token, a refusal by the request pipeline, a failing store, an unexpected failure. They state the form of those answers that local Epic understands. They are tested against a stub and are not replayed against a host.

## Rules that the fixtures show

* A successful answer has status 200, also when it created something.
* A failure answer of an operation is the failure record of Epic's tools: `code`, `failure`, `message` and `writeOutcome`. The status follows the failure kind: Validation 400, Forbidden 403, NotFound 404, Conflict 409, Throttled 429, OutcomeUnknown 500, Unavailable 503.
* An upload is a `PUT` under its upload ID. Sending it again with the same content answers with the same receipt and `created: false`. An upload that is refused after it began (no such index or folder, another upload with its ID or filename) states `writeOutcome: NotCommitted`; one that is refused before (a value that breaks a rule, no such workspace) states `Rejected`. Local Epic passes on what the host states.
* A document is returned whole as `text/markdown`. A host may give the text a strong `ETag`. Local Epic keeps a text that has one in memory, within a bound, and names the tag in `If-None-Match` at the next read of that document. A host that still has that text answers 304 without a body, after it checked the token and the document as for any read. A host that gives no `ETag`, or a weak one, is sent no `If-None-Match` and answers every read with the text.
* A host that refuses a request because it handles too many answers 429 and may name the seconds to wait in `Retry-After`, as a whole number. Local Epic reports a throttle with that time, at least one second and at most one hour. It does not read a `Retry-After` that is a date.
* A list is answered in pages. A request states the largest body it wants in `maxBytes`, and the answer names the page that follows in `next`, which is null on the last page. A host may give a smaller page than was asked for; the fixtures ask for 4 MiB where a list of a few hundred bytes is to come in one page. Of the two lists of an answer, the one whose entries refer to the other comes first: documents before folders, indexes before workspaces. A request without `maxBytes`, and one with an `after` that the host cannot place, are refused as validation failures.
* Local Epic ignores a member it does not know, so a host may add members. A member that is missing or null where a record needs a value makes the answer unusable.
* A host states what it offers at `GET /api/index/contract`: `{ "version": 1, "operations": [ ] }`, with the operations by the names `catalog`, `sources`, `createIndex`, `createFolder`, `upload`, `readDocument`, `listDossiers`, `readDossier`, `readDossierPage`, `readDossierSource`, `readDossierDraft`, `readDossierActivity`, `saveDossier`, `uploadDossierSource`, `admitDocument` and `readDocumentOriginal`. The path needs a token like every other. Local Epic reads the answer before an operation beyond the first six and keeps it for five minutes. It refuses an operation that the answer does not name before it sends anything of it, and it ignores a name it does not know. A host that answers 404 there is taken as a host of the first six operations. The version is raised when a member or an operation is removed or renamed; from a host with a higher version than it knows, local Epic uses the first six operations only.

## Maintenance

`IndexApiContractTests` in `tests/Epic.ContractTests/ConnectedMode` checks every file. To write the numbered files again from the reference host of the tests, run that class with `EPIC_REGENERATE_INDEX_API_FIXTURES=1` and review the difference. The `stub-` files are written by hand.
