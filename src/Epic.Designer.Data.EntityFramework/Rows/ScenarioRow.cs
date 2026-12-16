namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Retains the authored scenario and protects the scoped root reference.
/// </summary>
internal sealed class ScenarioRow
{
    /// <summary>
    /// The workspace that owns the scenario. Part of the key.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The domain the scenario belongs to. Part of the key.
    /// </summary>
    public required string DomainId { get; init; }

    /// <summary>
    /// The identity of the scenario within its domain. Part of the key.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The title of the scenario.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The stored JSON document with the narrative of the scenario.
    /// </summary>
    public required string Narrative { get; init; }

    /// <summary>
    /// The title of the section the scenario is filed in, empty for the unnamed section, or null for a
    /// scenario without a placement. The other placement columns are null exactly when this one is.
    /// </summary>
    public required string? Section { get; init; }

    /// <summary>
    /// The group of the scenario inside its section, or null for none.
    /// </summary>
    public required string? SectionGroup { get; init; }

    /// <summary>
    /// The order of the section among the sections of the domain. The same for every scenario of a section.
    /// </summary>
    public required int? SectionOrder { get; init; }

    /// <summary>
    /// The position of the scenario in its section, from zero.
    /// </summary>
    public required int? Position { get; init; }

    /// <summary>
    /// Whether the scenario is the overview of its group. At most one scenario per group.
    /// </summary>
    public required bool IsGroupOverview { get; init; }

    /// <summary>
    /// The root flow the scenario enters, or null while it has none.
    /// </summary>
    public required Guid? ProcessFlowId { get; init; }

    /// <summary>
    /// The version of the scenario that guards against concurrent edits.
    /// </summary>
    public required long Version { get; init; }
}
