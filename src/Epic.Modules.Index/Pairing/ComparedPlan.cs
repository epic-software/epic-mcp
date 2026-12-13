namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Holds a comparison and the plan of a publish that follows from it, computed from one reading of the two places.
/// </summary>
/// <param name="Comparison">The comparison.</param>
/// <param name="Plan">
/// The plan, or <see langword="null"/> when this PC does not hold the index or the dossier that was asked, so that
/// there is nothing to publish. On a host that does not offer an operation that the publish needs, the plan sends
/// nothing and leaves each thing with that reason.
/// </param>
internal sealed record ComparedPlan(IndexComparison Comparison, PublishPlan? Plan);
