namespace Epic.Workspace.Contracts;

/// <summary>
/// Holds one page of the automated runs of a hosted repository.
/// </summary>
/// <remarks>
/// Equality compares <see cref="Runs"/> by reference, so two pages with the same runs in two arrays are not equal.
/// </remarks>
/// <param name="TotalCount">
/// The number of runs the provider announces for the repository, over all pages. A run that starts or is deleted
/// between two reads changes it. The provider can cap the number, so it is no proof of how many runs exist, and it can
/// be larger than the number of runs that can be read, which ends at <see cref="MaximumPage"/>.
/// </param>
/// <param name="Runs">
/// The runs of this page in the order of the provider, newest first, at most 100. Empty for a page after the last run.
/// </param>
public sealed record HostedRunPage(long TotalCount, HostedRun[] Runs)
{
    /// <summary>
    /// The last page a caller may ask for. With 100 runs a page, the newest 10,000 runs can be read.
    /// </summary>
    public const int MaximumPage = 100;
}
