using System.Collections.Immutable;

namespace Epic.Designer.Domain;

/// <summary>
/// Holds the scenarios of one section of a domain and guards the rules they share: one section order,
/// one position per scenario, groups that stay together and one overview per group.
/// </summary>
/// <remarks>
/// Built from the retained scenarios of the section and used for one edit. The unnamed section, with an
/// empty title, also holds the scenarios without a placement. Scenarios retained before these rules were
/// enforced may break them; such a section is repaired by <see cref="Reorder"/>, and a scenario whose
/// placement does not change is never checked against the others.
/// </remarks>
public sealed class ScenarioSection
{
    private readonly ImmutableArray<Scenario> _scenarios;

    /// <summary>
    /// Takes the retained scenarios of the section.
    /// </summary>
    /// <param name="title">The section title, or empty for the unnamed section.</param>
    /// <param name="scenarios">Every retained scenario of that section in one domain.</param>
    /// <exception cref="DefinitionRuleException">A scenario belongs to another section.</exception>
    public ScenarioSection(string title, IEnumerable<Scenario> scenarios)
    {
        Title = title;
        _scenarios = [.. scenarios];
        if (_scenarios.Any(scenario => (scenario.Placement?.Section ?? "") != title))
        {
            throw new DefinitionRuleException("Every scenario must belong to the selected section.");
        }
    }

    /// <summary>
    /// The section title, or empty for the unnamed section.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Checks a new or revised scenario against the other scenarios of the section.
    /// </summary>
    /// <param name="candidate">The scenario as it will be stored. Its placement names this section.</param>
    /// <param name="previous">The retained scenario with the same ID, or null for a new one.</param>
    /// <remarks>
    /// One overview per group holds for every save. The section order, the free position and the unbroken
    /// groups are checked only when the scenario is new or its placement changed.
    /// </remarks>
    /// <exception cref="FlowConflictException">The group of the scenario already has another overview.</exception>
    /// <exception cref="DefinitionRuleException">
    /// The placement names another section, a different section order or a taken position, or it would split a group.
    /// </exception>
    public void Admit(Scenario candidate, Scenario? previous)
    {
        if (candidate.Placement is not { } placed || placed.Section != Title)
        {
            throw new DefinitionRuleException("Every scenario must belong to the selected section.");
        }

        Scenario[] others = _scenarios.Where(scenario => scenario.Id != candidate.Id && scenario.Placement is not null).ToArray();
        if (placed.IsGroupOverview && others.Any(other => other.Placement is { IsGroupOverview: true } existing && existing.Group == placed.Group))
        {
            throw new FlowConflictException("This scenario group already has an overview.");
        }

        if (previous?.Placement == placed || others.Length == 0)
        {
            return;
        }

        int order = others.Min(other => other.Placement!.SectionOrder);
        if (placed.SectionOrder != order)
        {
            throw new DefinitionRuleException($"This section has order {order}. A scenario that joins it takes the same order.");
        }

        if (others.Any(other => other.Placement!.Position == placed.Position))
        {
            throw new DefinitionRuleException($"Position {placed.Position} is taken in this section. Append the scenario, or reorder the section.");
        }

        RequireUnbrokenGroups(others.Append(candidate).OrderBy(scenario => scenario.Placement!.Position)
            .Select(scenario => scenario.Placement!.Group));
    }

    /// <summary>
    /// Applies a complete new order to the section as one edit.
    /// </summary>
    /// <param name="order">Every scenario of the section once, in the new order, with the version the caller read.</param>
    /// <returns>
    /// The scenarios in the new order at positions from zero. A scenario whose position or section order changed has its next
    /// version; the others are the retained instances.
    /// </returns>
    /// <exception cref="FlowConflictException">
    /// The order misses a scenario, names one twice, names one of another section, or carries a stale version.
    /// </exception>
    /// <exception cref="DefinitionRuleException">An ID is blank, or the order splits a group.</exception>
    public ImmutableArray<Scenario> Reorder(IReadOnlyList<ScenarioOrderEntry> order)
    {
        if (order.Count != _scenarios.Length)
        {
            throw new FlowConflictException("The section's scenarios changed. Reload the sidebar and try again.");
        }

        int sectionOrder = _scenarios.Length == 0 ? ScenarioPlacement.UnfiledSectionOrder
            : _scenarios.Min(scenario => scenario.Placement?.SectionOrder ?? ScenarioPlacement.UnfiledSectionOrder);
        var remaining = _scenarios.ToDictionary(scenario => scenario.Id, StringComparer.Ordinal);
        ImmutableArray<Scenario>.Builder ordered = ImmutableArray.CreateBuilder<Scenario>(order.Count);
        foreach (ScenarioOrderEntry entry in order)
        {
            if (!remaining.Remove(DefinitionRules.Text(entry.Id, "Scenario ID", required: true), out Scenario? scenario))
            {
                throw new FlowConflictException("The order must contain each current scenario in the section once.");
            }

            Scenario.RequireVersion(entry.ExpectedVersion, scenario.Version);
            ordered.Add(scenario.MoveTo(ordered.Count, sectionOrder));
        }

        RequireUnbrokenGroups(ordered.Select(scenario => scenario.Placement!.Group));
        return ordered.MoveToImmutable();
    }

    private static void RequireUnbrokenGroups(IEnumerable<string?> groupsInOrder)
    {
        var started = new HashSet<string>(StringComparer.Ordinal);
        string? current = null;
        foreach (string? group in groupsInOrder)
        {
            if (group == current)
            {
                continue;
            }

            // A group that starts a second run was interrupted by another group or by an ungrouped scenario.
            if (group is not null && !started.Add(group))
            {
                throw new DefinitionRuleException("Keep scenarios in the same group together.");
            }

            current = group;
        }
    }
}

/// <summary>
/// Names one scenario in a requested order together with the version the caller read.
/// </summary>
public readonly record struct ScenarioOrderEntry(string? Id, long ExpectedVersion);
