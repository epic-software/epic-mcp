# Implementation evidence and work item links on a host

A PC that is connected to a host can record implementation evidence and work item links on that host. The PC reads the provider; the host stores the record and serves it, to this PC and to every other reader. This page describes the design as it is built and what a host must register.

## Scenario

| Part | Text |
| --- | --- |
| Who | A person who works on a PC with Epic, is signed in to a host and may write Designer models there. |
| Given | The scenario, its steps and their requirements are on the host. The PC has a provider connection to the service of the repository or work item, and a credential in its environment. |
| When | The person asks to record how far a step implements a requirement, or to link a work item, and the tool call passes `storage: connected`. |
| Then | The PC checks access and reads the code or the item at the provider. It sends one typed request with the complete record. The host checks it against its own model, stores it with the signed-in person as the author, and answers a receipt. The result on the PC names the storage `connected`. |
| And | Nothing is stored on the PC. The host reads no provider and gets no credential, so what it stores is reported by the sender and checked by nobody else. |
| Unless | The wording or the latest assessment changed since it was read, the step is in no flow of the scenario, a value breaks a rule below, or the host keeps no evidence. Then nothing is stored and the result says why. |

## Where the parts are

| Part | Place |
| --- | --- |
| Contracts of the stored side | `IDesignerSourceRecords`, `IDesignerEvidenceRecords`, `IDesignerWorkItemRecords` in [`Epic.Designer.Contracts`](../src/Epic.Designer.Contracts/IDesignerRecords.cs) |
| Services of the stored side | [`Epic.Designer/Records`](../src/Epic.Designer/Records) |
| Request types | [`Epic.Designer/Requests`](../src/Epic.Designer/Requests), listed in `DesignerRequestTypes.Evidence` |
| Provider read of the PC, record on the host | [`Epic.Designer/Connected`](../src/Epic.Designer/Connected) |
| Send primitive | [`DesignerHostRequests`](../src/Epic.Designer.Data.Remote/Hosting/DesignerHostRequests.cs) |
| Routes | [`DesignerEndpoints`](../src/Epic.Modules.Designer.Api/DesignerEndpoints.cs) |

The rules of an assessment are in one place, `EvidenceAdmission`, for a PC and for a host. What differs is a choice of the composition. `ISourceVisibility` and `IWorkItemDetails` decide what a trace shows: on a PC they ask the provider on every read, on a host they return what was recorded.

## The send primitive

`DesignerHostRequests.SendAsync` takes the name of a request type, a target, an input and, when the caller has them, a request ID and preconditions. It returns the effects and the difference of the receipt. A later request type needs no other code to be sent.

- The PC makes the request ID before the first send.
- When the host does not confirm the request, the identical envelope is sent once more. The host answers a repeat from its record. Two answers to the repeat settle the outcome: that the request was applied, and `not_committed`, which says that no send of it was. After any other answer, also a refusal, the outcome is reported as unknown, because the answer says nothing about the first send.
- An unknown outcome is settled by making the same call again, with the same update ID for an assessment. A registration, a link and an unlink state an end state, so another request with the same content stores nothing twice.
- The requests of one tool call, from the first read to the read-back and the repeat, go out as one sign-in. When somebody else signs in on the PC in the meantime, the next request is not sent.
- When the host applied a write and the result cannot be read back, the outcome is reported as unknown and not as a failure to store.
- A refusal becomes the failure that the local service throws for the same fault: validation, not found, conflict, or unavailable storage.

## Request types

All are version 1. A shared host offers them when its storage states `DesignerStoragePorts.Evidence`. A PC does not offer them: its tools read the provider first, and a request there could store what nobody checked.

| Type | Target | Input |
| --- | --- | --- |
| `designer.register_git_source` | workspace | `provider`, `serviceUrl`, `organization`, `nativeRepositoryId`, `repositoryLocator`, `repositoryName` |
| `designer.record_implementation_update` | scenario | `stepId`, `requirementId`, `sourceId`, `refName`, `scannedHeadCommit`, `scannedAtUtc`, `expectedRequirementVersion`, `expectedStepVersion`, `assessment`, `summary`, `locations`, optional `expectedLatestUpdateId` and `gaps` |
| `designer.redact_implementation_update` | implementation update | optional `location` (from 1, all when left out) and `reason` |
| `designer.link_scenario_work_item`, `designer.link_requirement_work_item` | scenario, requirement | `provider`, `serviceUrl`, `externalId`, `displayKey`, `title`, `url`, `organization` |
| `designer.unlink_scenario_work_item`, `designer.unlink_requirement_work_item` | scenario, requirement | `referenceId`, optional `reason` |

A location has `relativePath`, `startLine`, `endLine`, `explanation`, `lastChangedCommit`, and optional `archiveEntryPath` and `excerpt`.

- The request ID is the ID of the implementation update.
- The author is the person the host signed in. No input has a field for it.
- `provider` is `GitHub` or `AzureDevOps`. A stored source shows it as `github` or `ado`, as a source of a PC does.
- An input has no preview ID. A preview exists only on the PC that made it.
- The effect of a registration is `registered` with the address of the source, also when nothing changed. The effect of a link is `linked` with the address of the scenario or requirement and the reference ID as its name. Its `reason` says how many other links show another title or address because of this one, and is absent when none does.

### What the host checks, and what it cannot

The host checks no provider. It cannot know whether a repository or a work item exists, whether the sender may read it, whether the code says what the assessment claims, or who chose the words. Every reader must treat a record as reported by the sender. Each read therefore carries who reported it and when: `recordedBy` and `recordedAtUtc` on an assessment, on a source and in `recorded` of a work item. The type descriptions say "Reported by the sender; the host checks no provider." How a shell shows this is not decided here.

The host does check that the values of a record fit each other, so a record cannot send a reader or another PC to an address outside the provider it names:

| Value | Rule |
| --- | --- |
| `serviceUrl` | For `GitHub` it is `https://github.com/`. For `AzureDevOps` it is one organization of Azure DevOps Services, `https://dev.azure.com/{organization}`; the older form `https://{organization}.visualstudio.com` is stored as that. Every other host, port or user name is refused. |
| `organization` of a repository | The address of the owner: `https://github.com/{owner}`, or the service URL at Azure DevOps. |
| `repositoryLocator`, `repositoryName` | `{owner}/{repository}` or `{project}/{repository}`, and its last part. The owner is the one of `organization`. |
| `nativeRepositoryId` | A positive whole number at GitHub, a UUID at Azure DevOps. It is stored in one form, so another spelling is the same source. |
| Work item | Azure DevOps only. `externalId` is a positive whole number, `displayKey` is that number with or without `#`, and `organization` is the one in the service URL. |
| `url` of a work item | The host builds it as `{serviceUrl}/{project}/_workitems/edit/{externalId}` and takes only the project from the sender. Another address is refused. |
| `scannedAtUtc` | At most 5 minutes later than the clock of the host. The latest update and the latest scan follow the time at which the host recorded them, never this value. |

GitHub Enterprise Server and Azure DevOps Server are refused. A PC does not support them either: it registers a provider connection by the same rule, `HostedServiceAddress.Normalize`. A PC resolves work items at Azure DevOps only, so a work item at GitHub is refused as well.

A PC does not trust the labels of a source either. It opens the repository by its ID and refuses, before it reads a branch or a file, when the provider names another provider, owner or locator than the host recorded. The message asks to register the repository again. This also happens after a rename or a move at the provider.

### Limits

| Text | At most | Allowed |
| --- | --- | --- |
| Titles, keys, names, IDs, organization, locator | 400 characters | One line |
| Service URL and address | 4,000 characters | One line |
| `summary`, `gaps`, `explanation`, `reason` | 2,000 characters each | Newlines and tabs |
| All excerpts of one update | 1 MiB together | Newlines and tabs |

Other control characters are refused in every text, and so are the characters that change the reading direction (U+202A to U+202E and U+2066 to U+2069). Outside an excerpt, characters that show nothing are refused too. A PC makes the title of a work item fit before it sends it, because the person cannot correct the title there.

A reader is never locked out by what writers stored:

| Read | Maximum | When there is more |
| --- | --- | --- |
| Trace of a scenario or a requirement | The 200 assessments recorded last and 200 work-item links | `moreEvidence`, `moreWorkItems` are `true`; absent when the trace is complete |
| `GET /sources` | 200 sources | `nextSkip` for the next page |
| Source list of a connected PC | 1,000 sources | `moreSources` is `true` |
| Work items of one scenario or requirement | 200 links | The next link is refused |

With these limits the largest trace stays below the 16 MiB that a PC reads.

### Versions

An update states three versions, because it depends on three things: the wording of the requirement, the wording of the step, and the latest update for the same step, requirement, source and branch. They are fields of the input. One `expectedVersion` could not carry them.

A source, a link and an unlink carry no version. A repository is identified by the provider's own ID, and its labels belong to the provider. A link has no content that somebody could overwrite: linking states that the item is linked, and unlinking states that it is not. Unlinking an item that is not linked changes nothing, and the receipt says so.

A workspace holds one record per work item. Linking it again, from any scenario or requirement, takes the title and the address of the last link for every link of that item, and the receipt says how many others changed. A source also has one record, with the labels of the last registration. An assessment keeps the labels, the wording and the author of the moment it was recorded, so a later registration does not change what it shows.

Requests take effect in the order in which they arrive. A link that is sent again after somebody unlinked the item, with a new request ID, links it again. The same request ID does not: it answers the first receipt.

### What a repeat compares

The host's record of requests must fingerprint the whole input, the type and the target. The fingerprint of the stored assessment is narrower: it omits the excerpt, the last-changed commit, the time of the scan and the scenario. A host whose record of requests compared less than the whole input would answer a changed request as if it were the first one. `RecordUpdate_SameRequestIdWithAnotherValue_IsRefused` in the contract tests states the expected answers. There are no Designer fixtures that another host can replay, so such a host needs a test with the same cases.

The identical request with the same ID answers the first receipt, also when another person sends it. The assessment stays the one of the first person, and its read names that person. A PC that finds an assessment under its update ID compares what the read shows. It cannot compare the latest update that the caller expected, or who sent it.

## The text of the code stays on the PC

Source text leaves the PC only when two things agree: the person allowed it for this host in the configuration of the PC, and the call sets `includeSource`. The argument is false unless the call sets it.

The setting is `EPIC_HOSTED_SOURCE_TEXT` in the environment of the Epic server in the configuration of the MCP client, next to `EPIC_HOSTED_URL`. Its value is the address of the host. It is off when it is absent or names another address, so it does not carry over to another host. Epic reads it once at start, and no tool of Epic changes it. When it is off, `includeSource: true` is refused before anything is read or sent, and the message names the setting.

| Call | What the host stores | What a reader gets in `excerpt` |
| --- | --- | --- |
| Without `includeSource` | Paths, line ranges, commits and explanations | `null`: the text was left out |
| With `includeSource: true` | The exact text as well | The text, or an empty text when the lines are empty |

The choice is made per recording. The same update ID with the other choice is a conflict.

### Removing text that was sent

`designer.redact_implementation_update` removes the excerpt of one code location, or of all of them. A reader then sees `null`, as when the text was left out at the start. It needs the same permission as recording, Designer write: text that was sent by mistake has to go quickly, and Designer has no action for an administrator. The record of requests keeps who removed it and when, and the receipt names the person. It cannot be undone, and a repeat of the recording does not bring the text back. A PC has no tool for it yet; it is sent with `designer_change` on the host.

| Can be removed | Cannot be removed |
| --- | --- |
| The excerpts of an update | Its paths, line ranges, commits, explanations, summary and gaps |
| | Its sources and the wording it reviewed |
| | Copies that somebody read before, and backups of the database |
| | A fingerprint of the original request in the record of requests, from which the text cannot be read |

A database can keep the bytes of a removed text in free pages until it reuses or compacts them. That is the task of whoever operates the host.

## Reads

Each read answers what was recorded and asks no provider.

| Route below `/api/designer/v1/workspaces/{workspaceId}` | Answer |
| --- | --- |
| `GET /sources?skip=` | `{ sources, nextSkip }`: at most 200 of `GitSourceDetail`, with `serviceUrl`, `recordedAtUtc` and `recordedBy`; `nextSkip` is `null` on the last page |
| `GET /sources/{sourceId}?ref=` | `RecordedGitSource`: the source and, for a branch, the head of its latest update |
| `GET /updates/{updateId}` | `ImplementationUpdateDetail` with its locations |
| `GET /steps/{stepId}/requirements/{requirementId}/updates?sourceId=&ref=&before=` | `ImplementationHistory`, 25 per page |
| `GET /domains/{domainId}/scenarios/{scenarioId}/trace` | `ScenarioTrace` with the latest updates and the work items per requirement, and `moreEvidence` or `moreWorkItems` when there are more |
| `GET /requirements/{requirementId}/trace` | `RequirementTrace`, with the same marks |
| `GET /domains/{domainId}/scenarios/{scenarioId}/work-items` | `WorkItemLinks` |

A work item is shown as it was at its last link. `recorded` gives its provider, the service URL, the time of the link and who made it; `item` has its web address. `GET /contract` states `"evidence":true` on a host that serves these routes, as in `{"version":1,"evidence":true,"catalog":true}`. Without evidence the answer has no `evidence` member, as before, and the routes do not exist.

`designer_read` also reads the two addresses that a receipt can name: `epic://designer/{workspaceId}/sources/{sourceId}` and `epic://designer/{workspaceId}/updates/{updateId}`. On such a host `designer_read` answers a requirement with its trace, as it does on a PC.

## Tools of a connected PC

The tools for Git sources, code inspection, evidence, traces and work items take the optional argument `storage`. Without it they work on the PC. With `connected` the record is on the host, and every ID in the call is an ID of the host. The recording tool then also needs `domainId` and `scenarioId`. Without `storage: connected` the recording tool refuses `domainId`, `scenarioId` and `includeSource`, because they would have no effect. Every result names its storage. A PC without a host lists none of these arguments, and its results are unchanged.

With `connected`, no read checks access at the provider. Everyone with Designer read on the host sees the paths, the explanations and the excerpts of a repository, also a person who may not read that repository.

Provider connections stay on the PC. For a source of the host, the PC finds its own connection to the same provider and service URL. When it has none, the call is refused with the advice to register the provider on this PC. A checkout is bound to a source of the PC only.

Evidence and links that are only in the database of a PC are not copied to a host.

## What a host must register to store and serve evidence and work item links

1. State the port: `IDesignerStorageProvider.Ports` returns `DesignerStoragePorts.Evidence`, with `Kind` `Shared`.
2. Register the stores that the module then requires. The composition stops when one is missing.
   - `IDesignerStore<IDesignerSourceReader, IDesignerSourceWriter>`
   - `IDesignerStore<IDesignerEvidenceReader, IDesignerEvidenceWriter>`
   - `IDesignerStore<IDesignerWorkItemReader, IDesignerWorkItemWriter>`
   - `IDesignerReadStore<IDesignerTraceReader>`
   - Each joins the open unit of `IDesignerRequestStore`, as the other stores do.
3. In a session that wraps the session of `Epic.Designer.Data.EntityFramework`, forward these port members:
   - `IDesignerWorkItemWriter.SaveReferenceAsync(WorkItemReference, CancellationToken)`
   - `IDesignerWorkItemReader.FindReferenceAsync` and `IDesignerWorkItemReader.CountLinksAsync`
   - `IDesignerRequirementWorkItemReader.RequirementWorkItemsAsync(Guid, string[], int? most, CancellationToken)`, which got `most`
   - `IDesignerTraceReader.LatestUpdatesAsync`, which got `int? most` before the token
   - `IDesignerSourceReader.SourcePageAsync(Guid, int skip, int count, CancellationToken)`
   - `IDesignerEvidenceWriter.LeaveOutExcerptsAsync(Guid, Guid, int? position, CancellationToken)`
4. Optionally register `IDesignerAuthor`. It names the person for the record from the origin of the request. Without it the author is the asker of the request, as the host states it. A request without a person is refused as `not_allowed`.
5. Do not register `ISourceVisibility` or `IWorkItemDetails`. The module registers both, and it stops the start when it finds a second one.
6. Keep a record of requests that fingerprints the whole input, as described under "What a repeat compares".
7. Map the API with `MapDesignerApi` after the module is composed. The routes and the statement in the contract follow from the registered services.
8. Add the columns below in a migration of the host. All are nullable, so existing rows stay valid.

| Table | Column | Type |
| --- | --- | --- |
| `DesignerGitRepositorySources` | `ServiceUrl` | text, at most 4,000 characters |
| `DesignerGitRepositorySources` | `RecordedAtUtc` | the type the host uses for a time |
| `DesignerGitRepositorySources`, `DesignerWorkItemReferences` | `RecordedBy` | text, as `RecordedBy` of an update |
| `DesignerWorkItemReferences` | `Provider`, `DisplayKey`, `Organization` | text, at most 400 characters |
| `DesignerWorkItemReferences` | `ServiceUrl`, `Url` | text, at most 4,000 characters |
| `DesignerWorkItemReferences` | `RecordedAtUtc` | the type the host uses for a time |
| `DesignerCodeLocations` | `Excerpt` | becomes nullable |

A migration back to a column that refuses `null` cannot keep the difference between a text that was left out and an empty one. The `Down` of the SQLite migration writes `[Epic: the source text of these lines was left out.]` into every excerpt that was left out, so none of them claims that the lines are empty. Going up again does not turn that sentence back into `null`.

The column `ProviderConnectionId` of a source and a work item reference holds an ID that is derived from the provider and the service URL. It names no row. A host must have no foreign key from it to a table of provider connections.

The module registers the rest: `IDesignerSourceRecords`, `IDesignerEvidenceRecords`, `IDesignerWorkItemRecords`, `IDesignerTraces`, `ISourceVisibility` as `RecordedSources` and `IWorkItemDetails` as `RecordedWorkItems`. None of them needs Git, SQLite, a provider client or a credential.

A host test that fixes the list of offered request types, the answer of `GET /contract` or the shape of a requirement read by address changes when the host states the port.

## Checks

- [`RecordedEvidenceTests`](../tests/Epic.ContractTests/ConnectedMode/RecordedEvidenceTests.cs): the request types, the routes and the composition without provider access.
- [`ConnectedEvidenceTests`](../tests/Epic.ContractTests/ConnectedMode/ConnectedEvidenceTests.cs): the tools of a connected PC against a host in the test process, and the send primitive.
- [`RecordedEvidenceRulesTests`](../tests/Epic.ContractTests/ConnectedMode/RecordedEvidenceRulesTests.cs): what the host refuses, the limits, the removal of text, other workspaces, other people and missing permissions.
- [`ConnectedEvidenceRulesTests`](../tests/Epic.ContractTests/ConnectedMode/ConnectedEvidenceRulesTests.cs): what a PC does not read or send, and outcomes that stay unknown.
- [`LayeringTests`](../tests/Epic.Architecture.Tests/LayeringTests.cs): the module and its API reach no Git, SQLite or provider project.
