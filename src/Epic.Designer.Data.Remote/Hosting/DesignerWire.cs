using Epic.Designer.Contracts;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Writes values that the typed requests cannot carry as null in the form that means the same to the host.
/// </summary>
internal static class DesignerWire
{
    /// <summary>
    /// Gives a narrative whose placement has no group an empty group, which the host also reads as no group. A typed
    /// request requires the member and refuses null for it.
    /// </summary>
    /// <param name="narrative">The narrative of a scenario.</param>
    /// <returns>The narrative as a typed request carries it.</returns>
    internal static ScenarioNarrative Narrative(ScenarioNarrative narrative) =>
        narrative.Placement is { Group: null } placement ? narrative with { Placement = placement with { Group = "" } } : narrative;
}
