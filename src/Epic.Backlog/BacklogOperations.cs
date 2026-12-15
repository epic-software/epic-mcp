using System.Text.Json.Serialization;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;

namespace Epic.Backlog;

/// <summary>
/// Keeps the same workspace IDs on different installations distinct.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<BacklogStorage>))]
public enum BacklogStorage
{
    /// <summary>
    /// Shared storage of the signed-in host.
    /// </summary>
    [JsonStringEnumMemberName("connected")]
    Connected,

    /// <summary>
    /// Private storage on the current installation.
    /// </summary>
    [JsonStringEnumMemberName("local")]
    Local
}

/// <summary>
/// Limits discovery to the workspace identity the picker needs.
/// </summary>
public sealed record BacklogWorkspace(Guid Id, string Code, string Name);

/// <summary>
/// The host lists its own workspaces. A local registration never grants access to one.
/// </summary>
public sealed record BacklogCatalog(BacklogWorkspace[] Workspaces);

/// <summary>
/// References a scenario by its authored identity, even when it has no process flow.
/// </summary>
public sealed record ScenarioChoice(string DomainId, string DomainName, string ScenarioId, string Title);

/// <summary>
/// A single review snapshot. Version covers both planning revisions and the current requirement wording.
/// </summary>
public sealed record BacklogView(Guid WorkspaceId, string Version, Plan Plan, RequirementDetail[] Requirements,
    ScenarioChoice[] Scenarios, Progress[] Progress, Readiness[] Readiness, Baseline[] CurrentScope,
    Guid BacklogId, BacklogChoice[] Backlogs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BacklogPage? Page = null);

/// <summary>
/// Identifies one slice of an editing summary, shared wording and baseline details.
/// The summary counts once. Each requirement, historical baseline and live scope counts once.
/// </summary>
public sealed record BacklogPage(string Snapshot, int Offset, int Total, string? Next, BacklogFragment? Fragment);

/// <summary>
/// Splits a single record too large for the transport, including a baseline with many copies of shared wording.
/// </summary>
public sealed record BacklogFragment(string Section, int Offset, int Length, string Base64);

/// <summary>
/// A named capture of the live obligations of one milestone.
/// </summary>
public sealed record CaptureBaseline(string MilestoneId, string Name);

/// <summary>
/// Exactly one aggregate change, protected by the version that the editor started from.
/// </summary>
public sealed record PlanChange(Guid OperationId, string ExpectedVersion, BacklogItem? Item = null, Milestone? Milestone = null,
    Gate? Gate = null, AcceptanceTest? Test = null, Observation? Evidence = null, ScenarioLink? Scenario = null,
    CaptureBaseline? Baseline = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? BacklogId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CreateBacklog = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RenameBacklog = null);

/// <summary>
/// A separate permission and operation protect acceptance, rejection and waivers.
/// </summary>
public sealed record ReviewDecision(Guid OperationId, string ExpectedVersion, string MilestoneId, string ExpectedScope,
    string Outcome, string Reason, string? GateId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? BacklogId = null);

/// <summary>
/// Omitting the wording version permits creation or exact reuse only.
/// </summary>
public sealed record RequirementChange(Guid OperationId, string Id, string Description, string? ExpectedVersion = null);

/// <summary>
/// Preserves the submitted identity because clients can apply different Unicode casing rules than Designer.
/// </summary>
public sealed record RequirementReceipt(Guid WorkspaceId, Guid OperationId, string SubmittedId, RequirementDetail Requirement);

/// <summary>
/// The durable identity of a successful planning edit, also returned for exact retries.
/// </summary>
public sealed record PlanReceipt(Guid WorkspaceId, Guid OperationId, long Revision, Guid BacklogId);

/// <summary>
/// The public application boundary shared by an installation and its remote adapter. Attribution belongs to the executing host.
/// </summary>
public interface IBacklogOperations
{
    /// <summary>
    /// Lists only workspaces visible to the caller.
    /// </summary>
    Task<BacklogCatalog> CatalogAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reads the current plan and assessment together.
    /// </summary>
    Task<BacklogView> ReadAsync(Guid workspaceId, CancellationToken cancellationToken, Guid? backlogId = null);

    /// <summary>
    /// Reads one bounded page under the same visibility and version checks as a complete review.
    /// </summary>
    async Task<BacklogView> ReadPageAsync(Guid workspaceId, CancellationToken cancellationToken, Guid? backlogId = null, string? cursor = null) =>
        BacklogPages.Project(await ReadAsync(workspaceId, cancellationToken, backlogId).ConfigureAwait(false), cursor, cancellationToken);

    /// <summary>
    /// Applies a scoped change once.
    /// </summary>
    Task<PlanReceipt> SaveAsync(Guid workspaceId, PlanChange change, CancellationToken cancellationToken);

    /// <summary>
    /// Records a human decision against a reviewed snapshot.
    /// </summary>
    Task<PlanReceipt> DecideAsync(Guid workspaceId, ReviewDecision decision, CancellationToken cancellationToken);

    /// <summary>
    /// Authors shared wording independently of a process step.
    /// </summary>
    Task<RequirementReceipt> RequirementAsync(Guid workspaceId, RequirementChange requirement, CancellationToken cancellationToken);
}

/// <summary>
/// Signals a scoped conflict, including operation identities reused for different content.
/// </summary>
public sealed class BacklogConflictException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Hides the difference between a missing workspace and one outside the caller's catalogue.
/// </summary>
public sealed class BacklogNotFoundException() : Exception("The requested workspace or backlog is unavailable.");

/// <summary>
/// Keeps a refused hosted read distinct from an empty plan.
/// </summary>
public sealed class BacklogAccessException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Reports whether a failed exchange could have committed.
/// </summary>
public sealed class BacklogStorageException(string message, bool outcomeUnknown = false, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>
    /// Requires reconciliation rather than a new edit.
    /// </summary>
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}

/// <summary>
/// Distinguishes a host-confirmed failure before commit from a generic service outage.
/// </summary>
/// <param name="Code">The outcome the host can establish for this write.</param>
public sealed record BacklogWriteFailure(string Code)
{
    /// <summary>
    /// The host knows that this request did not commit any change.
    /// </summary>
    public static BacklogWriteFailure NotCommitted { get; } = new("backlog.writeNotCommitted");
}
