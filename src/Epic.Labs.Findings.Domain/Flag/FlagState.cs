namespace Epic.Labs.Findings.Domain.Flag;

/// <summary>
/// Uses the retained recommendation's terminal verdicts; business approval remains unrecorded.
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
