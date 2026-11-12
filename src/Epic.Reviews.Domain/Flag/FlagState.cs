namespace Epic.Reviews.Domain.Flag;

/// <summary>
/// Names the editable state and two terminal outcomes of a local Flag review.
/// </summary>
public enum FlagState
{
    /// <summary>
    /// Content remains editable before a verdict.
    /// </summary>
    Raised,
    /// <summary>
    /// An accepted revision and distinct Finding identity are pinned.
    /// </summary>
    Accepted,
    /// <summary>
    /// Review ended without creating a Finding.
    /// </summary>
    Dismissed
}
