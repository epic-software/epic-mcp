using Epic.Designer.Contracts;

namespace Epic.UnitTests.Designer;

/// <summary>
/// Stands in for the Designer services: records each call with its arguments, and answers with the value or the
/// failure that a test gives.
/// </summary>
internal sealed class DesignerServicesDouble : IDesignerDefinitions, IDesignerProcesses, IDesignerScenarioCreation, IDesignerRequirements
{
    /// <summary>
    /// Gets the calls in their order, as <see cref="DesignerRequestHarness.Call"/> writes them.
    /// </summary>
    internal List<string> Calls { get; } = [];

    /// <summary>
    /// Gets or sets what the next operation returns.
    /// </summary>
    internal object? Answer { get; set; }

    /// <summary>
    /// Gets or sets the failure that the next operation throws, or <see langword="null"/> to answer.
    /// </summary>
    internal Exception? Failure { get; set; }

    public Task<DomainDetail> SaveDomainAsync(Guid workspaceId, string? domainId, DomainInput input, CancellationToken cancellationToken) =>
        Respond<DomainDetail>(nameof(SaveDomainAsync), workspaceId, domainId, input);

    public Task<ConceptDetail> SaveConceptAsync(Guid workspaceId, string domainId, string? conceptId, ConceptInput input, CancellationToken cancellationToken) =>
        Respond<ConceptDetail>(nameof(SaveConceptAsync), workspaceId, domainId, conceptId, input);

    public Task<ConceptDetail> CreateMemberAsync(Guid workspaceId, string domainId, string sourceId, string role, ConceptInput input,
        CancellationToken cancellationToken) =>
        Respond<ConceptDetail>(nameof(CreateMemberAsync), workspaceId, domainId, sourceId, role, input);

    public Task<FieldDetail> SaveFieldAsync(Guid workspaceId, string domainId, string conceptId, string? fieldId, FieldInput input,
        CancellationToken cancellationToken) =>
        Respond<FieldDetail>(nameof(SaveFieldAsync), workspaceId, domainId, conceptId, fieldId, input);

    public Task RemoveFieldAsync(Guid workspaceId, string domainId, string conceptId, string fieldId, long expectedVersion,
        CancellationToken cancellationToken) =>
        Respond<object?>(nameof(RemoveFieldAsync), workspaceId, domainId, conceptId, fieldId, expectedVersion);

    public Task<RelationshipDetail> SaveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, string targetId, string kind,
        long? expectedVersion, CancellationToken cancellationToken) =>
        Respond<RelationshipDetail>(nameof(SaveRelationshipAsync), workspaceId, domainId, sourceId, role, targetId, kind, expectedVersion);

    public Task RemoveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, long expectedVersion,
        CancellationToken cancellationToken) =>
        Respond<object?>(nameof(RemoveRelationshipAsync), workspaceId, domainId, sourceId, role, expectedVersion);

    public Task<ScenarioDetail> SaveScenarioAsync(SaveScenario request, CancellationToken cancellationToken) =>
        Respond<ScenarioDetail>(nameof(SaveScenarioAsync), request);

    public Task<ScenarioDetail[]> ReorderScenariosAsync(ReorderScenarios request, CancellationToken cancellationToken) =>
        Respond<ScenarioDetail[]>(nameof(ReorderScenariosAsync), request);

    public Task<ScenarioDetail> SetScenarioFlowAsync(SetScenarioFlow request, CancellationToken cancellationToken) =>
        Respond<ScenarioDetail>(nameof(SetScenarioFlowAsync), request);

    public Task<ProcessFlowResult> SaveFlowAsync(SaveProcessFlow request, CancellationToken cancellationToken) =>
        Respond<ProcessFlowResult>(nameof(SaveFlowAsync), request);

    public Task<ScenarioCreationPreview> PreviewAsync(ScenarioCreationPlan plan, CancellationToken cancellationToken) =>
        Respond<ScenarioCreationPreview>(nameof(PreviewAsync), plan);

    public Task<ScenarioCreationReceipt> CreateAsync(ScenarioCreationPlan plan, Guid idempotencyKey, CancellationToken cancellationToken) =>
        Respond<ScenarioCreationReceipt>(nameof(CreateAsync), plan, idempotencyKey);

    public Task<RequirementDetail> EditRequirementAsync(EditRequirement request, CancellationToken cancellationToken) =>
        Respond<RequirementDetail>(nameof(EditRequirementAsync), request);

    public Task<StepRequirementLinkReceipt> LinkRequirementAsync(LinkStepRequirement request, CancellationToken cancellationToken) =>
        Respond<StepRequirementLinkReceipt>(nameof(LinkRequirementAsync), request);

    public Task<bool> UnlinkRequirementAsync(Guid workspaceId, Guid stepId, string requirementId, CancellationToken cancellationToken) =>
        Respond<bool>(nameof(UnlinkRequirementAsync), workspaceId, stepId, requirementId);

    public Task<RequirementDetail[]> ListRequirementsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        Read(Requirements, nameof(ListRequirementsAsync));

    public Task<DomainDetail[]> ListDomainsAsync(Guid workspaceId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<DomainModel> ReadDomainAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        Read(Domains.Count > 0 ? Domains.Dequeue() : null, nameof(ReadDomainAsync));

    public Task<ScenarioDetail[]> ListScenariosAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ScenarioReference[]> ListScenarioChoicesAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ProcessFlowDetail[]> ListFlowsAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        Read(FlowLists.Count > 0 ? FlowLists.Dequeue() : null, nameof(ListFlowsAsync));

    public Task<ProcessFlowResult> ReadFlowAsync(Guid workspaceId, string domainId, Guid flowId, CancellationToken cancellationToken) =>
        Read(Flows.GetValueOrDefault(flowId), nameof(ReadFlowAsync));

    /// <summary>
    /// Gets the models that the reads of a domain answer, one per read, in their order.
    /// </summary>
    internal Queue<DomainModel> Domains { get; } = new();

    /// <summary>
    /// Gets the lists of flows that the reads of the flows of a domain answer, one per read, in their order.
    /// </summary>
    internal Queue<ProcessFlowDetail[]> FlowLists { get; } = new();

    /// <summary>
    /// Gets the flows that a read of one flow answers, by their ID.
    /// </summary>
    internal Dictionary<Guid, ProcessFlowResult> Flows { get; } = [];

    /// <summary>
    /// Gets or sets the shared requirements that a read of the list answers.
    /// </summary>
    internal RequirementDetail[]? Requirements { get; set; }

    private Task<T> Respond<T>(string operation, params object?[] arguments)
    {
        Calls.Add(DesignerRequestHarness.Call(operation, arguments));
        return Failure is { } failure ? Task.FromException<T>(failure) : Task.FromResult((T)Answer!);
    }

    // A read that a handler makes in the unit of its operation answers what the test gave, and is not a call of the
    // operation. Without an answer it fails as the service fails; a read that the test gave neither for is a read that
    // the handler must not make.
    private Task<T> Read<T>(T? value, string operation) where T : class => (value, Failure) switch
    {
        ({ } given, _) => Task.FromResult(given),
        (null, { } failure) => Task.FromException<T>(failure),
        _ => throw new NotSupportedException($"The test gave no answer for {operation}.")
    };
}
