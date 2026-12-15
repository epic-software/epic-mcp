using System.ComponentModel;
using Epic.Backlog;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Backlog;

/// <summary>
/// Names the installation alongside each result so clients never infer a destination from a workspace ID.
/// </summary>
internal sealed record BacklogResult<T>(string DataNotice, BacklogStorage Storage, string? Host, T Data) : IThirdPartyTextResult;

/// <summary>
/// Keeps connected reads and writes on the selected installation, including after refusal or timeout.
/// </summary>
[McpServerToolType]
internal sealed partial class BacklogTools(BacklogStores stores, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Discovers the selected installation's workspaces.
    /// </summary>
    internal const string CatalogName = "backlog_catalog";

    /// <summary>
    /// Reads the plan for review.
    /// </summary>
    internal const string ReadName = "backlog_read";

    /// <summary>
    /// Applies a revision.
    /// </summary>
    internal const string ChangeName = "backlog_change";

    /// <summary>
    /// Records a judgement.
    /// </summary>
    internal const string DecideName = "backlog_decide";

    /// <summary>
    /// Authors shared wording.
    /// </summary>
    internal const string RequirementName = "backlog_requirement_save";

    private const string DesignerRead = "designer.read";
    private const string DesignerWrite = "designer.write";
    private static readonly ToolEnvelope s_envelope = new("Backlog access is not authorized.", Classify);

    /// <summary>
    /// Discovers the host without sending any local workspace metadata to it.
    /// </summary>
    /// <param name="storage">Choose connected or local. Omission selects connected when configured.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpServerTool(Name = CatalogName, Title = "List Backlog workspaces", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(BacklogResult<BacklogCatalog>))]
    [Description("Lists the accessible workspaces of one Backlog storage. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> Catalog(CancellationToken cancellationToken, BacklogStorage? storage = null) =>
        Run(storage ?? (stores.Address is null ? BacklogStorage.Local : BacklogStorage.Connected),
            CatalogName, service => service.CatalogAsync(cancellationToken));

    /// <summary>
    /// Loads the current scope and outstanding blockers.
    /// </summary>
    /// <param name="storage">Storage returned by backlog_catalog.</param>
    /// <param name="workspaceId">Workspace ID from that catalogue.</param>
    /// <param name="backlogId">Omit to open the original backlog and list all names. Pass an ID from backlogs to open that plan.</param>
    /// <param name="cursor">Omit on the first read. Pass page.next unchanged for the next records of the same review.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpServerTool(Name = ReadName, Title = "Review a backlog", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(BacklogResult<BacklogView>))]
    [Description("Lists workspace backlogs and reads the selected plan, including proposals, milestones, gates, tests, shared requirements, scenarios, progress and readiness. Follow page.next until absent before editing. Restart after a conflict. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> Read(BacklogStorage storage, Guid workspaceId, CancellationToken cancellationToken, Guid? backlogId = null,
        string? cursor = null) =>
        Run(storage, ReadName, service => service.ReadPageAsync(workspaceId, cancellationToken, backlogId, cursor));

    /// <summary>
    /// Keeps retries tied to the exact edit that was reviewed.
    /// </summary>
    /// <param name="storage">Explicit local or connected destination from backlog_read.</param>
    /// <param name="workspaceId">Workspace ID from the same read.</param>
    /// <param name="change">Supply one record, backlogId, the expectedVersion from backlog_read and a new operationId UUID. Reuse it only for identical retries.</param>
    /// <param name="cancellationToken">Cancels this call.</param>
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpServerTool(Name = ChangeName, Title = "Change a backlog", ReadOnly = false, Destructive = true, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(BacklogResult<PlanReceipt>))]
    [Description("Creates or renames a backlog, or saves a complete item, milestone, gate, acceptance test, scenario link, observation or named baseline. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> Change(BacklogStorage storage, Guid workspaceId, PlanChange change, CancellationToken cancellationToken) =>
        Run(storage, ChangeName, service => service.SaveAsync(workspaceId, change, cancellationToken));

    /// <summary>
    /// Requires a separate permission for a human judgement.
    /// </summary>
    /// <param name="storage">Explicit local or connected destination from backlog_read.</param>
    /// <param name="workspaceId">Workspace ID from the same read.</param>
    /// <param name="decision">Use backlogId, a fresh operationId UUID, the latest version and readiness scope, plus the person's outcome and reason.</param>
    /// <param name="cancellationToken">Cancels this call.</param>
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpServerTool(Name = DecideName, Title = "Record a milestone or gate decision", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(BacklogResult<PlanReceipt>))]
    [Description("Records a decision the user explicitly made after reviewing the current blockers. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> Decide(BacklogStorage storage, Guid workspaceId, ReviewDecision decision, CancellationToken cancellationToken) =>
        Run(storage, DecideName, service => service.DecideAsync(workspaceId, decision, cancellationToken));

    /// <summary>
    /// Shares wording with Designer even before a process step exists.
    /// </summary>
    /// <param name="storage">Explicit local or connected destination from backlog_read.</param>
    /// <param name="workspaceId">Workspace ID from the same read.</param>
    /// <param name="requirement">New operationId UUID, shared ID and wording. Supply the previous descriptionVersion as expectedVersion to edit. Read back the wording after an uncertain save.</param>
    /// <param name="cancellationToken">Cancels this call.</param>
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    [McpServerTool(Name = RequirementName, Title = "Save a shared requirement", ReadOnly = false, Destructive = true, Idempotent = false,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(BacklogResult<RequirementReceipt>))]
    [Description("Creates or edits requirement wording shared by all uses in the selected workspace. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> Requirement(BacklogStorage storage, Guid workspaceId, RequirementChange requirement, CancellationToken cancellationToken) =>
        Run(storage, RequirementName, service => service.RequirementAsync(workspaceId, requirement, cancellationToken));

    private Task<CallToolResult> Run<T>(BacklogStorage storage, string tool, Func<IBacklogOperations, Task<T>> execute)
    {
        bool write = tool is not CatalogName and not ReadName;
        List<string> actions = [WorkspaceActions.Read, BacklogActions.Read];
        if (write)
        {
            actions.Add(WorkspaceActions.Write);
            actions.Add(BacklogActions.Write);
            if (storage == BacklogStorage.Connected)
            {
                actions.Add(BacklogActions.Share);
            }
        }

        if (tool == DecideName)
        {
            actions.Add(BacklogActions.Decide);
        }

        if (tool != CatalogName && storage == BacklogStorage.Local && stores.DesignerEnabled)
        {
            actions.Add(DesignerRead);
            if (tool == RequirementName)
            {
                actions.Add(DesignerWrite);
            }
        }

        return s_envelope.RunAsync<BacklogResult<T>>(authorization, actions, write, async () =>
        {
            IBacklogOperations selected = stores.Resolve(storage)
                ?? throw new PlanningException("The selected Backlog storage is not configured.");
            T result = await execute(selected).ConfigureAwait(false);
            return new(ThirdPartyText.Notice("the selected Epic backlog"), storage, stores.Address, result);
        }).AsTask();
    }

    private static ModuleOperationFailure? Classify(Exception error) => error switch
    {
        PlanningException or DesignerValidationException => new(ModuleFailure.Validation, error.Message),
        BacklogConflictException or DesignerConflictException => new(ModuleFailure.Conflict, error.Message),
        BacklogAccessException => new(ModuleFailure.Forbidden, error.Message),
        BacklogNotFoundException or DesignerNotFoundException => new(ModuleFailure.NotFound, error.Message),
        BacklogStorageException storage => Failure(error, storage.OutcomeUnknown),
        WorkspaceStorageException storage => Failure(error, storage.OutcomeUnknown),
        DesignerStorageException storage => Failure(error, storage.OutcomeUnknown),
        _ => null
    };

    private static ModuleOperationFailure Failure(Exception error, bool unknown) =>
        new(unknown ? ModuleFailure.OutcomeUnknown : ModuleFailure.Unavailable, error.Message, error);
}
