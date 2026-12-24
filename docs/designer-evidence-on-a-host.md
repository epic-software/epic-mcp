# Implementation evidence and work item links on a host

A PC that is connected to a host can record implementation evidence and work item links on that host. The PC reads the provider; the host stores the record and serves it, to this PC and to every other reader. This page describes the design as it is built and what a host must register.

## Scenario

| Part | Text |
| --- | --- |
| Who | A person who works on a PC with Epic, is signed in to a host and may write Designer models there. |
| Given | The scenario, its steps and their requirements are on the host. The PC has a provider connection to the service of the repository or work item, and a credential in its environment. |
| When | The person asks to record how far a step implements a requirement, or to link a work item, and the tool call passes `storage: connected`. |
| Then | The PC checks access and reads the code or the item at the provider. It sends one typed request with the complete record. The host checks it against its own model, stores it with the signed-in person as the author, and answers a receipt. The result on the PC names the storage `connected`. |
| And | Nothing is stored on the PC. The host reads no provider and gets no credential. |
| Unless | The wording or the latest assessment changed since it was read, the step is in no flow of the scenario, or the host keeps no evidence. Then nothing is stored and the result says why. |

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
- When the host does not confirm the request, the identical envelope is sent once more. The host answers a repeat from its record. When the repeat is not confirmed either, the outcome is reported as unknown.
- A refusal becomes the failure that the local service throws for the same fault: validation, not found, conflict, or unavailable storage.

## Request types

All are version 1. A shared host offers them when its storage states `DesignerStoragePorts.Evidence`. A PC does not offer them: its tools read the provider first, and a request there could store what nobody checked.

| Type | Target | Input |
| --- | --- | --- |
| `designer.register_git_source` | workspace | `provider`, `serviceUrl`, `organization`, `nativeRepositoryId`, `repositoryLocator`, `repositoryName` |
| `designer.record_implementation_update` | scenario | `stepId`, `requirementId`, `sourceId`, `refName`, `scannedHeadCommit`, `scannedAtUtc`, `expectedRequirementVersion`, `expectedStepVersion`, `assessment`, `summary`, `locations`, optional `expectedLatestUpdateId` and `gaps` |
| `designer.link_scenario_work_item`, `designer.link_requirement_work_item` | scenario, requirement | `provider`, `serviceUrl`, `externalId`, `displayKey`, `title`, `url`, `organization` |
| `designer.unlink_scenario_work_item`, `designer.unlink_requirement_work_item` | scenario, requirement | `referenceId`, optional `reason` |

A location has `relativePath`, `startLine`, `endLine`, `explanation`, `lastChangedCommit`, and optional `archiveEntryPath` and `excerpt`.

- The request ID is the ID of the implementation update.
- The author is the person the host signed in. No input has a field for it.
- `provider` is `GitHub` or `AzureDevOps`. A stored source shows it as `github` or `ado`, as a source of a PC does.
- An input has no preview ID. A preview exists only on the PC that made it.
- The address of a work item lies below its service URL, so a reader never gets a link that leads elsewhere.
- The effect of a registration is `registered` with the address of the source, also when nothing changed. The effect of a link is `linked` with the address of the scenario or requirement and the reference ID as its name.

### Versions

An update states three versions, because it depends on three things: the wording of the requirement, the wording of the step, and the latest update for the same step, requirement, source and branch. They are fields of the input. One `expectedVersion` could not carry them.

A source, a link and an unlink carry no version. A repository is identified by the provider's own ID, and its labels belong to the provider. A link has no content that somebody could overwrite: linking states that the item is linked, and unlinking states that it is not. Linking twice leaves one link with the latest title. Unlinking an item that is not linked changes nothing, and the receipt says so.

## The text of the code stays on the PC

The recording tool has the argument `includeSource`. It is false unless the call sets it.

| Call | What the host stores | What a reader gets in `excerpt` |
| --- | --- | --- |
| Without `includeSource` | Paths, line ranges, commits and explanations | `null`: the text was left out |
| With `includeSource: true` | The exact text as well | The text, or an empty text when the lines are empty |

The choice is made per recording, and there is no setting on the host. The same update ID with the other choice is a conflict: a recorded update does not change.

## Reads

Each read answers what was recorded and asks no provider.

| Route below `/api/designer/v1/workspaces/{workspaceId}` | Answer |
| --- | --- |
| `GET /sources` | `GitSourceDetail[]`, with `serviceUrl` and `recordedAtUtc` |
| `GET /sources/{sourceId}?ref=` | `RecordedGitSource`: the source and, for a branch, the head of its latest update |
| `GET /updates/{updateId}` | `ImplementationUpdateDetail` with its locations |
| `GET /steps/{stepId}/requirements/{requirementId}/updates?sourceId=&ref=&before=` | `ImplementationHistory`, 25 per page |
| `GET /domains/{domainId}/scenarios/{scenarioId}/trace` | `ScenarioTrace` with the latest updates and the work items per requirement |
| `GET /requirements/{requirementId}/trace` | `RequirementTrace` |
| `GET /domains/{domainId}/scenarios/{scenarioId}/work-items` | `WorkItemLinks` |

A work item is shown as it was at its last link. `recorded` gives its provider, the service URL and the time of the link; `item` has its web address. `GET /contract` answers `{"version":1,"evidence":true}` on a host that serves these routes. Without evidence the answer is `{"version":1}`, as before, and the routes do not exist.

`designer_read` also reads the two addresses that a receipt can name: `epic://designer/{workspaceId}/sources/{sourceId}` and `epic://designer/{workspaceId}/updates/{updateId}`. On such a host `designer_read` answers a requirement with its trace, as it does on a PC.

## Tools of a connected PC

The tools for Git sources, code inspection, evidence, traces and work items take the optional argument `storage`. Without it they work on the PC. With `connected` the record is on the host, and every ID in the call is an ID of the host. The recording tool then also needs `domainId` and `scenarioId`. Every result names its storage. A PC without a host lists none of these arguments, and its results are unchanged.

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
3. Forward the new port member `IDesignerWorkItemWriter.SaveReferenceAsync(WorkItemReference, CancellationToken)` in a session that wraps the session of `Epic.Designer.Data.EntityFramework`.
4. Optionally register `IDesignerAuthor`. It names the person for the record from the origin of the request. Without it the author is the asker of the request, as the host states it. A request without a person is refused as `not_allowed`.
5. Map the API with `MapDesignerApi` after the module is composed. The routes and the statement in the contract follow from the registered services.
6. Add the columns below in a migration of the host. All are nullable, so existing rows stay valid.

| Table | Column | Type |
| --- | --- | --- |
| `DesignerGitRepositorySources` | `ServiceUrl` | text, at most 4,000 characters |
| `DesignerGitRepositorySources` | `RecordedAtUtc` | the type the host uses for a time |
| `DesignerWorkItemReferences` | `Provider`, `DisplayKey`, `Organization` | text, at most 400 characters |
| `DesignerWorkItemReferences` | `ServiceUrl`, `Url` | text, at most 4,000 characters |
| `DesignerWorkItemReferences` | `RecordedAtUtc` | the type the host uses for a time |
| `DesignerCodeLocations` | `Excerpt` | becomes nullable |

The column `ProviderConnectionId` of a source and a work item reference holds an ID that is derived from the provider and the service URL. It names no row. A host must have no foreign key from it to a table of provider connections.

The module registers the rest: `IDesignerSourceRecords`, `IDesignerEvidenceRecords`, `IDesignerWorkItemRecords`, `IDesignerTraces`, `ISourceVisibility` as `RecordedSources` and `IWorkItemDetails` as `RecordedWorkItems`. None of them needs Git, SQLite, a provider client or a credential.

A host test that fixes the list of offered request types, the answer of `GET /contract` or the shape of a requirement read by address changes when the host states the port.

## Checks

- [`RecordedEvidenceTests`](../tests/Epic.ContractTests/ConnectedMode/RecordedEvidenceTests.cs): the request types, the routes and the composition without provider access.
- [`ConnectedEvidenceTests`](../tests/Epic.ContractTests/ConnectedMode/ConnectedEvidenceTests.cs): the tools of a connected PC against a host in the test process, and the send primitive.
- [`LayeringTests`](../tests/Epic.Architecture.Tests/LayeringTests.cs): the module and its API reach no Git, SQLite or provider project.
