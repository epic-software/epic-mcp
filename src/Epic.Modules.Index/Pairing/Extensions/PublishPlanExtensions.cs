using Epic.Index.Pairing;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Keeps the preview text format at the tool boundary.
/// </summary>
internal static class PublishPlanExtensions
{
    /// <summary>
    /// Formats a typed application plan for the tools that carry it between calls.
    /// </summary>
    internal static string ToText(this PublishPlan plan) =>
        PublishPlanText.Write(new(plan.Index, plan.DossierId, plan.PublishMine, plan.Digest));
}
