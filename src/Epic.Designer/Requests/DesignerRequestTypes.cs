namespace Epic.Designer.Requests;

/// <summary>
/// Lists the request types of Designer.
/// </summary>
public static class DesignerRequestTypes
{
    /// <summary>
    /// What every request type of Designer starts with, and what its list of request types is read by.
    /// </summary>
    public const string Module = "designer";

    /// <summary>
    /// The name of the precondition that carries the version a person last read of what a request edits.
    /// </summary>
    public const string ExpectedVersion = "expectedVersion";

    /// <summary>
    /// Gets every request type that changes a Designer model, in the order a caller reads them. A kind of installation offers the ones
    /// that state actions for it.
    /// </summary>
    public static IReadOnlyList<Epic.Requests.RequestType<DesignerRequestOperations>> All { get; } =
    [
        new SaveDomainRequest(),
        new SaveConceptRequest(),
        new CreateMemberRequest(),
        new SaveFieldRequest(),
        new RemoveFieldRequest(),
        new SaveRelationshipRequest(),
        new RemoveRelationshipRequest(),
        new CreateScenarioRequest(),
        new SaveScenarioRequest(),
        new ReorderScenariosRequest(),
        new SetScenarioFlowRequest(),
        new SaveFlowRequest(),
        new EditRequirementRequest(),
        new LinkRequirementRequest(),
        new UnlinkRequirementRequest()
    ];

    /// <summary>
    /// Gets the request types that store what a PC read at a provider, in the order a caller reads them. A shared host
    /// offers them after <see cref="All"/> when its storage keeps evidence.
    /// </summary>
    public static IReadOnlyList<Epic.Requests.RequestType<DesignerRequestOperations>> Evidence { get; } =
    [
        new RegisterGitSourceRequest(),
        new RecordImplementationUpdateRequest(),
        new RedactImplementationUpdateRequest(),
        new LinkScenarioWorkItemRequest(),
        new UnlinkScenarioWorkItemRequest(),
        new LinkRequirementWorkItemRequest(),
        new UnlinkRequirementWorkItemRequest()
    ];
}
