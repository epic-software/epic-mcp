namespace Epic.Designer;

/// <summary>
/// Bounds a trace on a storage that other people fill, so that what one person stores never makes the trace too large for
/// another to read.
/// </summary>
/// <param name="Assessments">The most assessments of one trace. Those recorded last are shown.</param>
/// <param name="WorkItems">The most work-item links of one trace, and of one scenario or requirement.</param>
public sealed record DesignerTraceLimits(int Assessments, int WorkItems)
{
    /// <summary>
    /// The bounds of a host.
    /// </summary>
    public static DesignerTraceLimits OfHost { get; } = new(200, 200);
}
