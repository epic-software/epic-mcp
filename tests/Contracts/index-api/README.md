# Index API fixtures

These files describe the HTTP contract between local Epic in connected mode and a host: the Index API of [the connected-mode design](../../../docs/connected-mode-technical-design.md), section 4.2. Each file is one request and its answer. Local Epic's remote Index operations are tested against them, and a host replays them against itself.

## Format

```json
{
  "operation": "upload",
  "request": { "method": "PUT", "path": "/api/index/…", "body": { } },
  "answer": { "status": 200, "contentType": "application/json; charset=utf-8", "body": { } },
  "connector": { "result": { } }
}
```

* `request` is what local Epic sends. `body` is present for a write and is JSON. Every request also carries `Authorization: Bearer <token>` and an `Accept` header; a write carries `Content-Type: application/json`.
* `answer` is what the host gives. `body` is the JSON of an answer with the media type `application/json`. `text` is the body of any other answer. An answer without `contentType` has no body.
* `connector` is what local Epic makes of the answer: `result`, or a `failure` with its kind, its `code` and, for a write, its `writeOutcome`. These are the values a tool reports.
* `operation` is present in the files that start with `stub-` and names the operation that is called.

## Two kinds of fixtures

**Numbered files** (`01-…` to `15-…`) are one workflow in order: an empty catalog, an index, a folder, an upload and its repeats, the listings, a document, and the refusals on the way. A host replays them in that order, as one signed-in person who may read and write Index data, against a workspace with the ID `10000000-0000-0000-0000-000000000010`, the code `fixture-workspace` and the name `Fixture workspace`, without indexes.

Two values are chosen by the host and differ per run:

| Placeholder | Taken from |
| --- | --- |
| `{{folderId}}` | `id` in the answer of `04-create-folder` |
| `{{documentId}}` | `receipt.documentId` in the answer of `07-upload` |

A replayer puts its own values in place of the placeholders before it sends a later request and before it compares a later answer.

**Files that start with `stub-`** are answers that a caller cannot make a host give: a refused token, a refusal by the request pipeline, a failing store, an unexpected failure. They state the form of those answers that local Epic understands. They are tested against a stub and are not replayed against a host.

## Rules that the fixtures show

* A successful answer has status 200, also when it created something.
* A failure answer of an operation is the failure record of Epic's tools: `code`, `failure`, `message` and `writeOutcome`. The status follows the failure kind: Validation 400, Forbidden 403, NotFound 404, Conflict 409, Throttled 429, OutcomeUnknown 500, Unavailable 503.
* An upload is a `PUT` under its upload ID. Sending it again with the same content answers with the same receipt and `created: false`. An upload that is refused after it began (no such index or folder, another upload with its ID or filename) states `writeOutcome: NotCommitted`; one that is refused before (a value that breaks a rule, no such workspace) states `Rejected`. Local Epic passes on what the host states.
* A document is returned whole as `text/markdown`.
* Local Epic ignores a member it does not know, so a host may add members. A member that is missing or null where a record needs a value makes the answer unusable.
* The contract has no version marker. One is added when a second version exists.

## Maintenance

`IndexApiContractTests` in `tests/Epic.ContractTests/ConnectedMode` checks every file. To write the numbered files again from the reference host of the tests, run that class with `EPIC_REGENERATE_INDEX_API_FIXTURES=1` and review the difference. The `stub-` files are written by hand.
