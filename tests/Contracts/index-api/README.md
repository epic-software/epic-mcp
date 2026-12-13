# Index API fixtures

These files describe the HTTP contract between local Epic in connected mode and a host: the Index API, section 4.2 of the connected-mode design. That design is `docs/local-mcp-technical-design.md` in the platform repository; [where the design is kept](../../../docs/connected-mode-technical-design.md) names its four documents. Each file is one request and its answer. Local Epic's remote Index operations are tested against them, and a host replays them against itself.

## Format

```json
{
  "operation": "upload",
  "request": { "method": "PUT", "path": "/api/index/…", "query": { }, "body": { } },
  "answer": { "status": 200, "contentType": "application/json; charset=utf-8", "body": { } },
  "connector": { "result": { } }
}
```

* `request` is what local Epic sends. `query` is present for a list and holds the values of the query, each to be escaped as a query value: `maxBytes`, and `after` for a page that is not the first. `body` is present for a write and is JSON. Every request also carries `Authorization: Bearer <token>` and an `Accept` header; a write carries `Content-Type: application/json`. A request names local Epic and the version of its build in `User-Agent`, as `Epic.Mcp.Host/<version>`. A host may ignore that header.
* `answer` is what the host gives. `body` is the JSON of an answer with the media type `application/json`. `text` is the body of any other answer. An answer without `contentType` has no body.
* `connector` is what local Epic makes of the answer: `result`, or a `failure` with its kind, its `code` and, for a write, its `writeOutcome`. These are the values a tool reports. It is absent in a file with a page that is not the last of its list, because local Epic reports a list only when it has every page, and in a file whose request local Epic does not send.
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
* A successful answer repeats what the request named, character for character: a created index its `workspaceId` and `shortKey`, a created folder its `workspaceId`, `indexKey` and `name`, a receipt its `uploadId`, `destination`, `folderId` and `originalFileName`, and every folder of a list its `workspaceId` and `indexKey`. Every document of a list is in a folder of that same list, over all its pages. Local Epic takes an answer that names something else for no confirmation: a read fails, and a write has an unknown outcome.
* A failure answer of an operation is the failure record of Epic's tools: `code`, `failure`, `message` and `writeOutcome`. The status follows the failure kind: Validation 400, Forbidden 403, NotFound 404, Conflict 409, Throttled 429, OutcomeUnknown 500, Unavailable 503.
* An upload is a `PUT` under its upload ID. Sending it again with the same content answers with the same receipt and `created: false`. An upload that is refused after it began (no such index or folder, another upload with its ID or filename) states `writeOutcome: NotCommitted`; one that is refused before (a value that breaks a rule, no such workspace) states `Rejected`.
* A failed write states in `writeOutcome` what the host knows of it. `Rejected` says that this attempt stored nothing. `NotCommitted` says more: the write is not stored, and no earlier send of it is either, so the app releases the upload that it kept for a repeat. A host states it only when it has looked for the earlier send. Local Epic passes on what the host states with a 404 or 409 of an upload, and with a 429 or a status of 500 and higher of every write. With another refusal it reports `Rejected`. A write that fails with a status of 500 or higher without one of these two values has an unknown outcome.
* The `message` of a failure is read by a person and by a model, and it is logged, so it holds no secret and no internal path. Local Epic uses it with the statuses 400, 403, 404, 409 and 503 and with a failed write of unknown outcome, as one line of at most 300 characters without control characters. `traceId` is optional and consists of letters, digits and hyphens. A message or a trace ID that repeats an access token of the call, or twelve characters in a row of one, is left out, and local Epic says its own words instead.
* A document is returned whole as `text/markdown`, in UTF-8. The body is the text of the document. The host leaves out the one byte order mark that the stored file may start with, and adds none of its own: `IIndexDocuments.ReadMarkdownAsync` of the open application layer gives the text in this form. Local Epic removes nothing, so a U+FEFF at the start of the body is content.
* A list is answered in pages. A request states the largest body it wants in `maxBytes`, and the answer names the page that follows in `next`, which is null on the last page. A host may give a smaller page than was asked for; the fixtures ask for 4 MiB where a list of a few hundred bytes is to come in one page. Of the two lists of an answer, the one whose entries refer to the other comes first: documents before folders, indexes before workspaces. A request without `maxBytes`, and one with an `after` that the host cannot place, are refused as validation failures.
* Local Epic ignores a member it does not know, so a host may add members. A member that is missing or null where a record needs a value makes the answer unusable.
* The contract has no version marker. One is added when a second version exists.

## Maintenance

`IndexApiContractTests` in `tests/Epic.ContractTests/ConnectedMode` checks every file. To write the numbered files again from the reference host of the tests, run that class with `EPIC_REGENERATE_INDEX_API_FIXTURES=1` and review the difference. The `stub-` files are written by hand.
