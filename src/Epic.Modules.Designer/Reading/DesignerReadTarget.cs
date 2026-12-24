namespace Epic.Modules.Designer.Reading;

/// <summary>
/// Names what one address of <c>designer_read</c> reads: one item or one list, always inside one workspace.
/// </summary>
/// <remarks>
/// The kinds are closed: each has one read in <see cref="DesignerReads"/>, and <see cref="DesignerReadAddress.Read"/>
/// is the only place that makes them. A new form of address is a new kind here, a new case there and a new read.
/// </remarks>
/// <param name="WorkspaceId">ID of the workspace the address names.</param>
internal abstract record DesignerReadTarget(Guid WorkspaceId)
{
    /// <summary>
    /// Says whether the address names a list, which is read in pages.
    /// </summary>
    internal virtual bool IsList => false;

    /// <summary>
    /// The workspace itself, which reads as <c>designer_catalog</c> answers.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    internal sealed record Workspace(Guid WorkspaceId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// The domains of a workspace.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    internal sealed record Domains(Guid WorkspaceId) : DesignerReadTarget(WorkspaceId)
    {
        /// <inheritdoc />
        internal override bool IsList => true;
    }

    /// <summary>
    /// One domain with its concepts, fields and relationships.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    internal sealed record Domain(Guid WorkspaceId, string DomainId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// One concept of a domain.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    /// <param name="ConceptId">ID of the concept.</param>
    internal sealed record Concept(Guid WorkspaceId, string DomainId, string ConceptId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// One field of a concept.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    /// <param name="ConceptId">ID of the concept that owns the field.</param>
    /// <param name="FieldId">ID of the field.</param>
    internal sealed record Field(Guid WorkspaceId, string DomainId, string ConceptId, string FieldId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// The relationship at a role of its source concept.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    /// <param name="SourceId">ID of the concept that holds the role.</param>
    /// <param name="Role">The role.</param>
    internal sealed record Relationship(Guid WorkspaceId, string DomainId, string SourceId, string Role) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// The scenarios of a domain, in catalogue order.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    internal sealed record Scenarios(Guid WorkspaceId, string DomainId) : DesignerReadTarget(WorkspaceId)
    {
        /// <inheritdoc />
        internal override bool IsList => true;
    }

    /// <summary>
    /// One scenario of a domain.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    /// <param name="ScenarioId">ID of the scenario.</param>
    internal sealed record Scenario(Guid WorkspaceId, string DomainId, string ScenarioId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// The process flows of a domain.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    internal sealed record Flows(Guid WorkspaceId, string DomainId) : DesignerReadTarget(WorkspaceId)
    {
        /// <inheritdoc />
        internal override bool IsList => true;
    }

    /// <summary>
    /// One process flow with its steps.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    /// <param name="FlowId">ID of the flow.</param>
    internal sealed record Flow(Guid WorkspaceId, string DomainId, Guid FlowId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// One step of a process flow.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="DomainId">ID of the domain.</param>
    /// <param name="FlowId">ID of the flow that owns the step.</param>
    /// <param name="StepId">ID of the step.</param>
    internal sealed record Step(Guid WorkspaceId, string DomainId, Guid FlowId, Guid StepId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// The shared requirements of a workspace.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    internal sealed record Requirements(Guid WorkspaceId) : DesignerReadTarget(WorkspaceId)
    {
        /// <inheritdoc />
        internal override bool IsList => true;
    }

    /// <summary>
    /// One shared requirement.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="RequirementId">ID of the requirement.</param>
    internal sealed record Requirement(Guid WorkspaceId, string RequirementId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// One Git source as it was recorded.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="SourceId">ID of the source.</param>
    internal sealed record Source(Guid WorkspaceId, Guid SourceId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// One recorded implementation update with its code locations.
    /// </summary>
    /// <param name="WorkspaceId">ID of the workspace.</param>
    /// <param name="UpdateId">ID of the update.</param>
    internal sealed record Update(Guid WorkspaceId, Guid UpdateId) : DesignerReadTarget(WorkspaceId);

    /// <summary>
    /// The list of request types of <c>designer_change</c>, or the contract of one. It names no workspace: the
    /// contracts belong to the installation.
    /// </summary>
    /// <param name="Address">The contract address, as the caller gave it.</param>
    internal sealed record Contract(string Address) : DesignerReadTarget(Guid.Empty);
}
